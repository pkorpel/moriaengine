# Networking & the protocol layer

## Two processes, two logins

A real UO client talks to **two separate server processes** in sequence:

1. **AuxiliaryServer** (port from `steamaux.ini`) handles account login: credentials, the
   server list, and server selection. Picking a server returns a redirect packet naming the
   real port to reconnect to.
2. **GameCore**, on that redirected port, handles the actual game session: a second login
   (`0x91`, game-server login - same credentials, different packet), the character list
   (`0xA9`), character creation/selection, and then the real game world.

Protocol tests in this repo (`Tests/Protocol/`) drive both legs explicitly - `TestLoginClient`
for the AuxiliaryServer leg, `TestGameClient` for the GameCore leg - because a real client
never skips either step.

## Auxiliary link ownership and startup output

GameCore keeps a named-pipe link to AuxiliaryServer. It serves two features:

- **The server list.** GameCore identifies itself and announces when its world is ready, so
  AuxiliaryServer lists the shard and redirects players to it.
- **The remote console.** Consoles connected to AuxiliaryServer can log in to the shard and run
  commands. Sending GameCore's log output to those consoles is called **forwarding**.

The link is a core service (`AuxiliaryLinkService`). It lives as long as the GameCore process:
it survives world and script reloads, and if AuxiliaryServer goes away or restarts, the link reconnects
and the shard reappears in the list. World startup never waits for AuxiliaryServer.

GameCore keeps its most recent console writes in memory, even when nobody is listening. It
replays them to each console after that console logs into the shard. Consoles watching boot
live may see some of those lines again at login. In `steamengine.ini`, `[auxiliaryLink]`
`ConsoleLogEntries` defaults to `10000`; `0` disables history without disabling live forwarding.

The protocol and reconnecting client are in the `SteamEngine.AuxiliaryLink` project; the generic
named-pipe transport is in `Communication`.

AuxiliaryServer composes its own listeners and registries in `AuxiliaryServerHost`, created by
`MainClass` with the process gate, endpoints, pipe name, timezone and Sphere-start
callback. The host owns the login listener, remote-console listener, SE named-pipe listener and
`GameServersManager`; the console listener owns its connected-console collection. Each listener accepts
an injected protocol and connection host. Production session factories receive their process host rather
than locating listener singletons. Startup binds login, console and SE listeners before invoking Sphere
startup; a failed start disposes the listeners. Shutdown stops login, console, then SE listeners so
console detachment can still notify shards.

The host subscribes to log forwarding at startup and unsubscribes during disposal. Log callbacks snapshot
consoles under a short registry lock, then send under each session's forwarding lock without taking the
host gate. Detachment disables forwarding before disposing the connection. Sphere setup checks start
after host publication, use the host's registry and gate, and stop with the host; callback failure is
logged and the next check is scheduled in `finally`.

This is process-owned constructor composition, not a second service orchestrator. AuxiliaryServer settings,
logging events and Sphere reconnect machinery remain static. Legacy Sphere callers reach the process
registries through `MainClass.Host`; connection-level Sphere reconnect timers remain outside host ownership.

## Game listener ownership

The game port (`[ports] game`, default 2595) belongs to a core service, `GameServer`.
It owns the `TcpServer<GameState>`. GameCore starts listening after
the world loads, before `Map.Init`, and stops listening at the start of shutdown, before `@shutdown`
runs. Script recompiles keep the listener and its connections. A failed bind leaves nothing running
and stops the boot. `GameClients`, published as `IGameClients`, owns connected clients,
broadcasts and the character links kept across a recompile.
Disposing the transport closes the listener and its connected sessions.

The composition root supplies the packet protocol, game synchronization gate, client registry,
language settings and logger to `GameServer`, which also acts as the connection host.
Before creating a `GameState`, it runs the global
`@denyClientAttach` check with the remote IP address; a refusal closes the connection without a
game session or a login-denied packet. An allowed state is created and registered with those
dependencies and its sender. A session uses
`IConnectionSender` for game-facing sends; the TCP connection implements it directly.
Gameplay helpers use the sender and receive session state separately when they need the character,
language or client version. Map session queries retain their allocation-free struct enumerators.
The incoming protocol and socket diagnostics use the concrete TCP connection. Transport factories and
listeners accept an `IConnectionHost`, allowing other processes and tests to substitute dispatch and
lifecycle handling without depending on GameCore.
Each connection host creates its state with the connection in one operation, returning null to refuse a
connection. The game listener registers the state with `GameClients` on attachment and removes it on
detachment. The connection stores the returned state. The standard `ConnectionHost` takes a state factory
and an attachment callback; state types need no parameterless constructor.
The protocol maps a wire ID to a pooled decoder without consulting login or character state.
`GameServer` checks that state and handles the decoded packet under the game lock.
A test can run `TcpServer` on an ephemeral port with a recording host that copies decoded
values before the packet returns to its pool, without running game handlers or loading a world.

Each connection owns a duplex byte transport, an asynchronous reader and one ordered writer.
TCP and named pipes use the same pumps. Framing, I/O and transport bookkeeping run outside the host gate;
the host gate serializes session attachment, packet dispatch and detachment. A separate lifecycle gate
protects the owner's connection registry and named-pipe listener. No lifecycle gate is held while
invoking host callbacks. The reader publishes the negotiated encryption mode after initialization;
a writer arriving during an initialization attempt waits for it. `IEncryption` implementations
must keep send and receive state independent, so encryption and decryption can run concurrently.
Socket writes continue until all bytes are written.
Transport owners receive an `ILogger` from their process and supply it to connections and packet
decoders. GameCore supplies its logger service; AuxiliaryServer and RemoteConsole supply their
process loggers. These use the process-wide logger underneath. A pooled decoder releases its logger when returned.

The outbound queue accounts for queued and in-flight bytes plus 64 bytes per entry. It does not
block the producer; exceeding its budget closes that connection with an explicit reason rather than
silently dropping or reordering packets. Closing cancels both pumps and closes the transport. The reader returns
its buffers after it has stopped using them, and queued immutable payloads remain valid until the
writer sends or abandons them. A connection can also stop dispatching incoming packets and close after
draining its queued sends; login denials use this path. A drain that takes longer than the connection's
drain timeout (10 seconds by default) closes and abandons the remaining output.
`[ports] maxPendingBytes` configures the game client's budget (default 16 MiB). This default is an
engineering safety limit, not a gameplay tuning value. Generic transport hosts can supply their own
`ConnectionOptions`.

Packet serialization or compression failure is logged and closes the affected connection without throwing
the preparation error into its producer. A reconnecting auxiliary link can establish another session after
bad output; its action dispatcher does not own the failed packet's exception.
`PacketGroup.Create()` creates a group for a single recipient, a broadcast, or a cached packet sequence.

The console server's writer coalesces queued groups for up to 333 ms into a bounded send buffer,
flushing early when the batch reaches half the buffer or the next queued group cannot fit.
Game connections send without that delay. Batching uses the writer task, not a separate timer callback.
`Completion` finishes after both connection pumps have stopped and their receive buffers are released.
Listener disposal closes its sessions without waiting on I/O tasks. Session detachment runs under the
host gate; transport teardown runs after the connection releases its own acquisition of that gate.
Named-pipe acceptance and unbinding share the lifecycle gate, and an accept callback cannot create
another listener after shutdown begins.

## Disconnect, lingering, and the logout delay (#261)

A TCP close (abrupt network loss or a client-initiated `0x01` disconnect packet) only
tears down the `GameState`/connection - `GameState.On_Close` nulls its `character`/
`account` refs and fires `Trigger_LogOut()` (the `@logout` script trigger plus the
overridable `On_LogOut()`), but by itself does **not** remove the character from the
world. `AbstractCharacter.Flag_Disconnected` is the actual "not present in the world"
flag (`Map.Disconnected`/`Map.Reconnected` move a character into/out of a special per-
sector list, and `CanSeeImplementation` filters out anything `Flag_Disconnected`) - and
nothing sets it at disconnect time, only at full removal. `AbstractCharacter.IsLingering`
(`IsPlayer && !Flag_Disconnected && GameState == null`) describes exactly this in-between
state: fully present, fully visible/interactable, just orphaned from any connection.

`Player.On_LogOut()` closes that gap with a classic UO-style logout delay: a
`CharLingeringTimer` (`Player.cs`) starts for `LogoutSettings.logoutDelaySeconds` (default
60, GM-tunable via `.settings`'s "Logout" category) - its `OnTimeout` calls `Disconnect()`
if the character `IsLingering` still, which sets `Flag_Disconnected` and actually removes
it from view. A visual effect (gated by `LogoutSettings.showLogoutEffect`, default on)
plays immediately at disconnect/timer-start, not at the delayed removal - it signals to
nearby players that someone is in the process of logging out, not that someone randomly
vanished. `Player.On_LogIn()` deletes the pending timer unconditionally (a no-op if none
exists) - this fires for both a brand-new login and a reconnect to an already-lingering
character (`GameState.cs`'s `GetLingeringCharacter()` check), so reconnecting within the
window just resumes the same still-standing body with no further effect.

Real finding while building this: a complete, correct implementation of this
(`CharLingeringTimer` itself, checking `IsLingering` before calling `Disconnect()`) already
existed in `Player.cs`, just never wired up - it sat commented out with a hardcoded 5s
delay, no settings, no effect. The only work needed was wiring it to `LogoutSettings` and
adding the effect call.

## `GameState`: the per-connection session object

`GameState` (`GameCore/Networking/GameState.cs:36`) is a `TagHolder` representing one live
connection's session: the `Character` it's controlling, update/vision range bookkeeping
(`RequestedUpdateRange`/`UpdateRange`/`SyncUpdateRange`, `GameState.cs:229-271` - a player's
effective update range is the lower of their requested range and their character's
`VisionRange`), and target-cursor state.

### Target-cursor state

```csharp
private OnTargon targonDeleg;
private OnTargonCancel targonCancelDeleg;
private object targonParameters;

public void Target(bool ground, OnTargon targonDeleg, OnTargonCancel targonCancelDeleg, object targonParameters) {
    this.targonDeleg = targonDeleg;
    this.targonCancelDeleg = targonCancelDeleg;
    this.targonParameters = targonParameters;
    ...
}
```

(`GameState.cs:285-293`) - calling `Target` arms exactly one pending target-cursor response.
`targonParameters` is a plain `object`, so it can carry anything a target handler needs
across the round trip (a tuple of values, a previously-targeted object from an earlier step
in a multi-step target chain, etc).

### `HandleTarget` - and the visibility check that gates it

`HandleTarget` (`GameState.cs:307-...`) decodes the client's target-cursor response (packet
`0x6C`) and dispatches to whatever was armed via `Target`. The field order matters: cancel
responses are signaled by the client sending the sentinel `x=0xffff, y=0xffff, targetUid=0,
z=0, model=0` (`GameState.cs:318`), not a separate packet type.

The important detail for anything driving this over real protocol: for a non-ground target,
the handler is only invoked if visibility passes first -

```csharp
if (!targGround) {
    Thing thing = Thing.UidGetThing(targetUid);
    if (thing != null) {
        if (self.CanSeeForUpdate(thing).Allow) {
            targ(this, thing, parameter);
            return;
        }
    }
}
```

(`GameState.cs:326-332`). A character genuinely cannot target something they can't see via
the real protocol path - there is no bypass. This has real consequences for both gameplay and
testing: a GM needs real elevated plevel (not just a cosmetic `IsGM`-returning flag flip) to
target their own invisible test item, and any test character needs to actually be standing
near a ground item before a target/pickup attempt can succeed for the reason the test
intends - otherwise a "too far away" denial and the denial the test is actually checking for
look identical from the outside (see [Writing tests](../07-testing/writing-tests.md#1-principles)).

## Packet base classes

- **`GameIncomingPacket`** (`GameCore/Networking/IncomingPackets.cs:28`) - plain base for
  fixed-size incoming packets; `Read()` just decodes a known byte layout directly.
- **`DynamicLenInPacket`** (`IncomingPackets.cs:32-44`) - base for variable-length packets.
  `Read()` is sealed: it decodes a 2-byte block-size prefix, checks enough data has actually
  arrived (`NeedMoreData` if not), delegates the real decoding to the abstract
  `ReadDynamicPart(int blockSize)`, then seeks past the whole block regardless of how much
  `ReadDynamicPart` itself consumed - a subclass that reads less than the declared block size
  doesn't desync the stream.

Outgoing packets are built via pooled packet objects (`Pool<T>.Acquire()`) and often grouped
into a `PacketGroup` for one send. A broadcast such as `IGameClients.SendToClientsWhoCanSee`
shares the group among its recipients. The sender serializes the packets once and prepares
wire bytes for each compression profile before enqueueing. Queues hold immutable bytes
independently of the builder's lifetime; the writer applies encryption for its own connection.

### Worked example: `GumpMenuSelectionInPacket` (`0xB1`)

`GumpMenuSelectionInPacket.ReadDynamicPart` (`IncomingPackets.cs:1568-1594`) is a useful
concrete reference for the dynamic-packet shape, and for a detail that's easy to get wrong
when constructing this packet from a test harness:

```csharp
protected override ReadPacketResult ReadDynamicPart(int blockSize) {
    this.SeekFromCurrent(4);                    // focus uid, unused by the server
    this.gumpUid = this.DecodeInt();
    this.pressedButton = this.DecodeInt();

    int switchesCount = this.DecodeInt();
    this.selectedSwitches = new int[switchesCount];
    for (int i = 0; i < switchesCount; i++) {
        this.selectedSwitches[i] = this.DecodeInt();
    }

    uint entriesCount = this.DecodeUInt();
    this.responseTexts = new ResponseText[entriesCount];
    for (int i = 0; i < entriesCount; i++) {
        ushort id = this.DecodeUShort();
        int len = this.DecodeUShort() * 2;      // char count -> byte count (UTF-16BE)
        string text = this.DecodeBigEndianUnicodeString(len);
        ...
    }
}
```

The wire layout is: `focusUid(4, ignored)` → `gumpUid(4)` → `pressedButton(4)` →
`switchesCount(4)` → `switchId(4) × switchesCount` → `entriesCount(4)` →
`[id(2) + charCount(2) + UTF-16BE chars] × entriesCount`. The switches array sits **before**
the text-entries array - a test harness constructing this packet (e.g. to drive a checkbox
dialog) has to compute each entry's byte offset dynamically based on `switchesCount`, not
assume a fixed offset for where the entries begin.
