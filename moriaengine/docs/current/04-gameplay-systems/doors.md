# Doors

Doors go by item type, as in Sphere: `t_door`, `t_door_locked`, `t_door_open`. Locking a door is a change of its type. Code:
`scripts/Basic/ItemClasses/Door.cs` (the `Door` class), `scripts/Basic/BasicTypes/type_buildings_doors.cs` (the locked type's key
check) and `scripts/Basic/ItemClasses/Locks.cs` (lock uids and keys, which chests and the lock spells use too). EreborNext's
`CItem.Use_Door` is the reference.

A door is a `Door` (an `Item`), its def a `DoorDef`: the converter gives every `t_door*` def that header, and the dupes of their
models too, so a door made from any of its models is a `Door`. A hand-written door def needs `[DoorDef ...]`. A door has no
triggers of its own: it is asked like anything else on a double click
([trigger catalog 1.10](../02-engine-core/trigger-catalog.md)).

A door is its def's model plus an offset of 0 to 15, the lowest bit being open. A swing changes the offset and moves the door to
where that model stands. `.flip` turns a door by the same offset, see [flip.md](flip.md).

- A double click swings it (`Door.On_DClick`).
- The client's OpenDoor macro double clicks the nearest `t_door` or `t_door_locked` within 4 tiles, standing open or closed.
  Sphere's macro takes the same types and leaves `t_door_open` out, though a double click swings one. Sphere's takes the first
  door its search finds and skips the touch test; here it is the nearest, and a normal double click with every check one has,
  the reach test included (a player action keeps a player's limits).
- An open door closes by itself after 60 seconds.
- A closed door stops walking: its tile is impassable and `IgnoreDoors` is off for players. NPCs don't open doors yet.
- A `t_door_locked` door on the ground wants a `t_key` with the same lock uid (Sphere's MORE1) in the clicker's pack, open or
  shut, as Sphere's `Use_Item`. A lock uid of 0 takes any key. A GM hears it's locked and goes through anyway. The check is the
  `t_door_locked` type's `@denyDClick` handler.
- A house lock makes a door `t_door_locked`. It then needs no key: the house's friends and above open it, by their rank on the
  house's list.
- A quest or other condition is a `@denyDClick` handler on the door: it refuses with its own message, or allows and cancels, which
  skips the key check (the q008 gate, `E_Q008Gate`). The door's type answers after its other handlers, so the quest's comes first.

A dupe of an item takes its master's type, so every model of a door is a door.

The world has no doors in the archive: Erebor's were placed live, GMs place them.

## Not ported

`t_portculis`: its macro entry and its own Z movement. Magic doors' face on a refused click.
