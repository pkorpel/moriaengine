using System;
using System.Reflection;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side helpers for Tests/Protocol/Core/WIP/MovementSourceTests.cs.</summary>
	public static class MovementSourceTests {
		private static Character stepper;
		private static int stepFromX;
		private static Item stepProbe;

		/// <summary>Sets up, queues and reports the step used to check its command source.</summary>
		[SteamFunction]
		public static void TestMovementSource(Character self, ScriptArgs sa) {
			string what = sa.Args.Trim().Trim('"');
			string line;
			switch (what) {
				case "stepsetup": {
						// Place a probe on the stepper's second tile.
						MovementSpeedTests.TestTeleportToOpenGround(self);
						VerificationTestUtils.CleanupNearbyNpcs(self, 12);
						self.Account.PLevel = 1; //a GM's steps are never queued
						self.Direction = Direction.East;
						stepper = self;
						E_StepSrcProbe.src = null;
						E_StepSrcProbe.stepped = null;
						int probeZ = self.GetMap().GetFixedZ(new Point4D(self.X + 2, self.Y, self.Z, self.M));
						Item probe = (Item) ThingDef.GetByDefname("i_gold").Create(self.X + 2, self.Y, probeZ, self.M);
						stepFromX = self.X;
						probe.AddTriggerGroup(SingletonScript<E_StepSrcProbe>.Instance);
						stepProbe = probe;
						line = "ready";
						break;
					}
				case "steppush": {
						// A second client's command sends one immediate step and queues the next.
						object movement = typeof(Networking.GameState).GetField("movementState", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(stepper.GameState);
						MethodInfo request = movement.GetType().GetMethod("MovementRequest", BindingFlags.NonPublic | BindingFlags.Instance);
						request.Invoke(movement, new object[] { Direction.East, false, (byte) 1 });
						// Exhaust the step reserves and make the next step wait for the movement thread.
						Type movementType = movement.GetType();
						foreach (string reserve in new[] { "lastStepReserve", "secondLastStepReserve", "thirdLastStepReserve" }) {
							movementType.GetField(reserve, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(movement, 0L);
						}
						movementType.GetField("nextMovementTime", BindingFlags.NonPublic | BindingFlags.Instance)
							.SetValue(movement, SteamEngine.Common.HighPerformanceTimer.TickCount + SteamEngine.Common.HighPerformanceTimer.SecondsToTicks(0.5));
						request.Invoke(movement, new object[] { Direction.East, false, (byte) 2 });
						line = "pushed queued=" + (stepper.X == stepFromX + 1) + " x=" + stepper.X;
						break;
					}
				case "stepresult": {
						line = "stepped=" + (E_StepSrcProbe.stepped == stepper) + " srcWasStepper=" + (E_StepSrcProbe.src == stepper)
							+ " src=" + ((E_StepSrcProbe.src == null) ? "null" : E_StepSrcProbe.src.ToString());
						if ((stepProbe != null) && !stepProbe.IsDeleted) {
							stepProbe.Delete();
						}
						break;
					}
				default:
					line = "unknown";
					break;
			}
			Console.WriteLine("MOVEMENT_SOURCE_TEST: " + what + " " + line + " |");
		}
	}

	/// <summary>Records the command source when a character steps on the probe item.</summary>
	public partial class E_StepSrcProbe : CompiledTriggerGroup {
		internal static object src;
		internal static Character stepped;

		public void on_step(TagHolder self, Character steppingChar) {
			src = Globals.Src;
			stepped = steppingChar;
		}
	}
}
