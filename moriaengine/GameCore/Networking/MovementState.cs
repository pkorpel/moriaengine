/*
	This program is free software; you can redistribute it and/or modify
	it under the terms of the GNU General Public License as published by
	the Free Software Foundation; either version 2 of the License, or
	(at your option) any later version.

	This program is distributed in the hope that it will be useful,
	but WITHOUT ANY WARRANTY; without even the implied warranty of
	MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
	GNU General Public License for more details.

	You should have received a copy of the GNU General Public License
	along with this program; if not, write to the Free Software
	Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA  02111-1307  USA
	Or visit http://www.gnu.org/copyleft/gpl.html
*/

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using SteamEngine.Common;

namespace SteamEngine.Networking {

	/// <summary>Queues and paces movement requests for one game session.</summary>
	public sealed class MovementState {
		// Base step intervals differ for walking, running and riding.
		private readonly long RunStepTime = HighPerformanceTimer.SecondsToTicks(0.18);
		private readonly long WalkStepTime = HighPerformanceTimer.SecondsToTicks(0.35);
		private readonly long RidingRunStepTime = HighPerformanceTimer.SecondsToTicks(0.09);
		private readonly long RidingWalkStepTime = HighPerformanceTimer.SecondsToTicks(0.18);

		private static LinkedList<MovementState> queue = new LinkedList<MovementState>();
		[SuppressMessage("Microsoft.Performance", "CA1823:AvoidUnusedPrivateFields")]
		private static Thread thread = InitThread();
		private static ManualResetEvent manualResetEvent = new ManualResetEvent(false);

		private readonly LinkedListNode<MovementState> listNode;

		private readonly SimpleQueue<MoveRequest> moveRequests = new SimpleQueue<MoveRequest>();
		private long lastStepReserve;
		private long secondLastStepReserve;
		private long thirdLastStepReserve;
		//private long lastMovementTime;
		private long nextMovementTime;

		private GameState gameState;

		private struct MoveRequest {
			internal Direction direction;
			internal bool running;
			internal byte sequence;

			internal MoveRequest(Direction direction, bool running, byte sequence) {
				this.direction = direction;
				this.running = running;
				this.sequence = sequence;
			}
		}

		private static Thread InitThread() {
			Thread thread = new Thread(Cycle);
			thread.IsBackground = true;
			thread.Start();
			return thread;
		}

		/// <summary>Processes one queued request per session on each worker cycle.</summary>
		static void Cycle() {
			while (manualResetEvent.WaitOne()) {
				long perfW0 = PerfCounters.Now(); //#1179
				// Packet dispatch takes these locks in the same order: globalLock, then queue.
				lock (MainClass.globalLock) {
					long perfT0 = PerfCounters.Acquired(perfW0);
					lock (queue) {
						LinkedListNode<MovementState> currentNode = queue.First;
						while (currentNode != null) {
							LinkedListNode<MovementState> nextNode = currentNode.Next;

							MovementState ms = currentNode.Value;
							if (ms.moveRequests.Count > 0) {
								// Movement triggers use this session's character as their source; restore it afterwards.
								ISrc packetSrc = Globals.Src;
								Globals.SetSrc(ms.gameState.Character);
								try {
									ms.ProcessMovement(ms.moveRequests.Dequeue());
								} finally {
									Globals.SetSrc(packetSrc);
								}
								if (ms.moveRequests.Count == 0) {
									queue.Remove(currentNode);
								}
							} else {
								queue.Remove(currentNode);
							}

							currentNode = nextNode;
						}

						if (queue.Count == 0) {
							manualResetEvent.Reset();
						}
					}
					PerfCounters.Held("MovementState.Cycle", perfT0);
				}

				Thread.Sleep(5);
			}
		}

		internal MovementState(GameState gameState) {
			this.listNode = new LinkedListNode<MovementState>(this);

			this.gameState = gameState;
		}

		/// <summary>Processes a request immediately or queues it behind pending movement. Caller holds globalLock.</summary>
		internal void MovementRequest(Direction direction, bool running, byte sequence) {
			lock (queue) {
				// Try the first request immediately; later requests retain their order.
				int requestCount = this.moveRequests.Count;
				if (requestCount == 0) {
					this.ProcessMovement(new MoveRequest(direction, running, sequence));
				} else {
					this.moveRequests.Enqueue(new MoveRequest(direction, running, sequence));
				}
				if ((requestCount == 0) && (this.moveRequests.Count == 1)) {
					queue.AddFirst(this.listNode);
					manualResetEvent.Set();
				}
			}
		}

		/// <summary>Handles turns immediately when no request is pending, and queues steps that arrive too early.</summary>
		private void ProcessMovement(MoveRequest mr) {
			AbstractCharacter ch = this.gameState.Character;
			if (ch == null) {
				this.moveRequests.Clear();
				return;
			}

			if (mr.direction != ch.Direction) {//no speedcheck if we're just changing direction
				if (this.moveRequests.Count == 0) {
					this.Movement(mr.direction, mr.running, mr.sequence);
				}
				return;
			}

			if ((this.CanMoveAgain(mr.running)) || (this.gameState.Account.PLevel >= Globals.PlevelOfGM)) {
				this.Movement(mr.direction, mr.running, mr.sequence);
			} else {
				this.moveRequests.Enqueue(mr);
			}
		}

		/// <summary>Checks step timing using the last three reserves and updates the deadline on success.</summary>
		private bool CanMoveAgain(bool running) {
			long currentTime = HighPerformanceTimer.TickCount;
			long diff = currentTime - this.nextMovementTime;

			//Logger.WriteInfo(MovementTracingOn, "Time between movement = "+HighPerformanceTimer.TicksToSeconds(currentTime-lastMovementTime));

			// Allow recent late steps to compensate for requests that arrive in a burst.
			long reserves = this.lastStepReserve + this.secondLastStepReserve + this.thirdLastStepReserve;

			if (diff + reserves >= 0) {
				//Logger.WriteInfo(MovementTracingOn, "Time later than allowed = "+HighPerformanceTimer.TicksToSeconds(diff + reserves));

				if (this.gameState.CharacterNotNull.Flag_Riding) {
					this.nextMovementTime = (currentTime + (running ? this.RidingRunStepTime : this.RidingWalkStepTime));
				} else {
					this.nextMovementTime = (currentTime + (running ? this.RunStepTime : this.WalkStepTime));
				}
				this.thirdLastStepReserve = this.secondLastStepReserve;
				this.secondLastStepReserve = this.lastStepReserve;
				this.lastStepReserve = Math.Max(diff, 0);
				//lastMovementTime = currentTime;//...because sometimes the client tends to send more steps at once (or it looks like that), but it still isn't speedhacking
				return true;
			}
			////Logger.WriteInfo(MovementTracingOn, "Delaying movement, the packet is "+seconds+" seconds early.");
			//if (MovementTracingOn) { 
			//    //we need not spam the console with warnings. Players simply can't speedhack, end of story.
			//    Logger.WriteWarning("The client "+LogStr.Ident(this)+" is moving too fast. The packet came "+
			//        LogStr.Number(HighPerformanceTimer.TicksToSeconds(-(diff + reserves)))+" s earlier than allowed.");
			//}
			return false;
		}

		/// <summary>Attempts movement and sends its acknowledgement or rejection to the client.</summary>
		private void Movement(Direction dir, bool running, byte sequence) {
			AbstractCharacter ch = this.gameState.CharacterNotNull;

			//Logger.WriteInfo(MovementTracingOn, "Moving.");
			bool success = ch.WalkRunOrFly(dir, running, true);	//true = we don't want to get a 0x77 for ourself, our client knows we're moving if it gets the verify move packet.
			if (success) {
				CharacterMoveAcknowledgeOutPacket packet = Pool<CharacterMoveAcknowledgeOutPacket>.Acquire();
				packet.Prepare(sequence, ch.GetHighlightColorFor(ch));
				this.gameState.Sender.SendSinglePacket(packet);
				// Send the character's pending changes promptly to other clients.
				CharSyncQueue.ProcessChar(ch);
			} else {

				CharMoveRejectionOutPacket packet = Pool<CharMoveRejectionOutPacket>.Acquire();
				packet.Prepare(sequence, ch);
				this.gameState.Sender.SendSinglePacket(packet);

				this.ResetMovementSequence();
			}
		}

		internal void ResetMovementSequence() {
			this.moveRequests.Clear();
		}
	}
}