using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using SteamEngine.Common;
using SteamEngine.Communication.NamedPipes;

namespace SteamEngine.AuxiliaryLink {
	/// <summary>
	/// Owns one reconnect loop and serializes protocol actions independently of game execution.
	/// Neither connecting nor receiving a packet waits for world readiness.
	/// </summary>
	public sealed class AuxiliaryLinkClient : IAuxiliaryLink, IDisposable {
		private readonly string pipeName, shardDirectory;
		private readonly ConsoleLogRelay logs;
		private readonly IAuxiliaryConsoleHost host;
		private readonly ILogger log;
		private readonly CancellationTokenSource stop = new();
		private readonly Channel<Action> actions = Channel.CreateUnbounded<Action>(new UnboundedChannelOptions { SingleReader = true });
		private readonly List<Action> pendingLogins = new();
		private readonly object transportGate = new();
		private NamedPipeClientFactory<AuxiliaryConnection> factory;
		private AuxiliaryConnection current;
		private Task connecting, dispatching;
		private bool ready;
		private int disposed;
		internal CancellationToken StopToken => stop.Token;

		public AuxiliaryLinkClient(string pipeName, string shardDirectory, ConsoleLogRelay logs, IAuxiliaryConsoleHost host, ILogger log) {
			this.pipeName = pipeName;
			this.shardDirectory = shardDirectory;
			this.logs = logs;
			this.host = host;
			this.log = log;
		}

		/// <summary>Starts workers without waiting for the auxiliary peer; constructors perform no I/O.</summary>
		public void Start() {
			ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
			if (factory != null) throw new InvalidOperationException("The auxiliary link has already started.");
			factory = new(new AuxiliaryProtocol(), transportGate, stop.Token, () => new AuxiliaryConnection(this),
				(state, connection) => state.On_Init(connection), log);
			dispatching = Task.Run(DispatchAsync);
			connecting = Task.Run(ConnectAsync);
		}

		private void Post(Action action) => actions.Writer.TryWrite(action);

		private async Task DispatchAsync() {
			try {
				await foreach (var action in actions.Reader.ReadAllAsync(stop.Token).ConfigureAwait(false)) {
					if (stop.IsCancellationRequested) break;
					lock (transportGate) action();
				}
			} catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
			catch (Exception ex) {
				log.WriteError("Auxiliary link dispatch failed", ex);
				stop.Cancel();
			}
		}

		private async Task ConnectAsync() {
			try {
				while (!stop.IsCancellationRequested) {
					try {
						var pipe = await factory.ConnectAsync(pipeName, stop.Token).ConfigureAwait(false);
						var session = pipe.State;
						try {
							await session.Closed.Task.WaitAsync(stop.Token).ConfigureAwait(false);
						} finally {
							lock (transportGate) {
								if (!session.Closed.Task.IsCompleted) pipe.Close("Auxiliary connection stopped");
							}
						}
					} catch (IOException ex) {
						log.WriteDebug("Auxiliary link unavailable: " + ex.Message);
					}
					await Task.Delay(TimeSpan.FromSeconds(1), stop.Token).ConfigureAwait(false);
				}
			} catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
			catch (Exception ex) {
				log.WriteError("Auxiliary link connection failed", ex);
				stop.Cancel();
			}
		}

		internal void Connected(AuxiliaryConnection session) => Post(() => {
			if (session.Closed.Task.IsCompleted) return;
			current = session;
			var packet = Pool<IdentifyGameServerPacket>.Acquire();
			packet.Prepare(shardDirectory);
			session.Pipe.SendSinglePacket(packet);
		});

		internal void Disconnected(AuxiliaryConnection session) => Post(() => {
			if (current != session) return;
			logs.SetForwarding(null);
			pendingLogins.Clear();
			current = null;
		});

		private bool IsCurrent(AuxiliaryConnection session) =>
			!stop.IsCancellationRequested && current == session && !session.Closed.Task.IsCompleted;

		internal void SetForwarding(AuxiliaryConnection session, bool enabled) => Post(() => {
			if (!IsCurrent(session)) return;
			logs.SetForwarding(enabled
				? text => Post(() => { if (IsCurrent(session)) SendLog(session, text); })
				: null);
			session.ForwardingKnown = true;
			FlushReadiness(session);
		});

		private static void SendLog(AuxiliaryConnection session, string text, int? consoleId = null) {
			// A string's UTF-8 bytes must fit the transport buffer, including the packet header.
			for (int offset = 0; offset < text.Length;) {
				int count = Math.Min(4000, text.Length - offset);
				if (offset + count < text.Length && char.IsHighSurrogate(text[offset + count - 1])) count--;
				string fragment = text.Substring(offset, count);
				if (consoleId is int target) {
					var packet = Pool<ConsoleLogStringPacket>.Acquire();
					packet.Prepare(target, fragment);
					session.Pipe.SendSinglePacket(packet);
				} else {
					var packet = Pool<LogStringPacket>.Acquire();
					packet.Prepare(fragment);
					session.Pipe.SendSinglePacket(packet);
				}
				offset += count;
			}
		}

		/// <summary>Announces world readiness on the active connection and any replacements.</summary>
		public void AnnounceReady() {
			Post(() => {
				ready = true;
				if (current != null) FlushReadiness(current);
			});
		}

		private void FlushReadiness(AuxiliaryConnection session) {
			if (!ready || !session.ForwardingKnown || session.ReadySent || !IsCurrent(session)) return;
			session.Pipe.SendPacketGroup(StartupFinishedPacket.group);
			session.ReadySent = true;
			var waiting = pendingLogins.ToArray();
			pendingLogins.Clear();
			foreach (var login in waiting) login();
		}

		internal void Login(AuxiliaryConnection session, int consoleId, string account, string password) => Post(() => {
			if (!IsCurrent(session)) return;
			if (session.ReadySent) _ = ReplyLoginAsync(session, consoleId, account, password);
			else pendingLogins.Add(() => { if (IsCurrent(session)) _ = ReplyLoginAsync(session, consoleId, account, password); });
		});

		private async Task ReplyLoginAsync(AuxiliaryConnection session, int consoleId, string account, string password) {
			try {
				bool success = await host.TryLoginAsync(account, password, session.Token).ConfigureAwait(false);
				void QueueReply(string[] history) => Post(() => {
					if (!IsCurrent(session)) return;
					var packet = Pool<ReplyAccountLoginPacket>.Acquire();
					packet.Prepare(consoleId, account, success);
					session.Pipe.SendSinglePacket(packet);
					foreach (string line in history) SendLog(session, line, consoleId);
				});
				// Queue the login and history together so subsequent live output cannot overtake the replay.
				if (success) logs.QueueSnapshot(QueueReply);
				else QueueReply([]);
			} catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
			catch (Exception ex) { log.WriteError("Auxiliary console login failed", ex); }
		}

		internal void Execute(AuxiliaryConnection session, int consoleId, string account, string password, string command) => Post(() => {
			if (IsCurrent(session)) _ = ExecuteAsync(session, consoleId, account, password, command);
		});

		private async Task ExecuteAsync(AuxiliaryConnection session, int consoleId, string account, string password, string command) {
			try {
				await host.ExecuteAsync(consoleId, account, password, command,
					line => Post(() => { if (IsCurrent(session)) SendConsoleLine(session, consoleId, line); }), session.Token).ConfigureAwait(false);
			} catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
			catch (Exception ex) { log.WriteError("Auxiliary console command failed", ex); }
		}

		public void SendConsoleLine(int consoleId, string line) => Post(() => {
			if (current != null && IsCurrent(current)) SendConsoleLine(current, consoleId, line);
		});

		private static void SendConsoleLine(AuxiliaryConnection session, int consoleId, string line) {
			var packet = Pool<ConsoleWriteLinePacket>.Acquire();
			packet.Prepare(consoleId, line);
			session.Pipe.SendSinglePacket(packet);
		}

		/// <summary>Cancels pending connection attempts and stops callbacks before closing the active transport.</summary>
		public void Dispose() {
			if (Interlocked.Exchange(ref disposed, 1) != 0) return;
			stop.Cancel();
			actions.Writer.TryComplete();
			connecting?.GetAwaiter().GetResult();
			dispatching?.GetAwaiter().GetResult();
			logs.SetForwarding(null);
			// No transport callback takes the game lock, so the host may dispose while it holds that lock.
			lock (transportGate) {
				if (current != null && !current.Closed.Task.IsCompleted) current.Pipe.Close("Auxiliary link stopped");
			}
			current = null;
			pendingLogins.Clear();
			factory?.Dispose();
			stop.Dispose();
		}
	}
}
