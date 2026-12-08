using System;
using System.Collections.Generic;

namespace SteamEngine.CompiledScripts {
	/// <summary>Server-side helper for Tests/Protocol/Core/WIP/ContextMenuTriggerTests.cs.</summary>
	public static class ContextMenuTriggerTests {
		internal static readonly List<string> log = new List<string>();

		/// <summary>@contextMenuSelect comes before the entry's action and its cancellation stops it.</summary>
		[SteamFunction]
		public static void TestShapeContextMenu(Character self) {
			// Prepare the same open-ground character state as the other trigger-shape probes.
			self.Account.PLevel = 1;
			MovementSpeedTests.TestTeleportToOpenGround(self);
			VerificationTestUtils.CleanupNearbyNpcs(self, 10);
			self.Hits = self.MaxHits;
			log.Clear();
			E_ContextMenuTriggerProbe.cancelMenu = false;
			Item dagger = (Item) ThingDef.GetByDefname("i_dagger").Create(self.X + 1, self.Y, self.Z, self.M);
			dagger.AddTriggerGroup(SingletonScript<E_ContextMenuTriggerProbe>.Instance);
			try {
				// An allowed selection runs the handler before its action.
				dagger.Trigger_ContextMenuSelect(self, 1);
				Console.WriteLine("SHAPE_CHECK: menuSelectBeforeAction=" + (string.Join(",", log) == "contextMenuSelect,action"));
				log.Clear();

				// A cancelled selection does not reach the entry's action.
				E_ContextMenuTriggerProbe.cancelMenu = true;
				dagger.Trigger_ContextMenuSelect(self, 1);
				Console.WriteLine("SHAPE_CHECK: menuSelectCancelStopsAction=" + (string.Join(",", log) == "contextMenuSelect"));
			} finally {
				E_ContextMenuTriggerProbe.cancelMenu = false;
				log.Clear();
				dagger.Delete();
			}
			Console.WriteLine("SHAPE_MENU_DONE");
		}
	}

	public partial class E_ContextMenuTriggerProbe : CompiledTriggerGroup {
		internal static bool cancelMenu;

		public void On_BuildContextMenu(Item self, ContextMenu menu, AbstractCharacter requester) {
			menu.Add(3006123, who => ContextMenuTriggerTests.log.Add("action"));
		}

		/// <summary>Records selection order and optionally cancels the entry action.</summary>
		public TriggerResult On_ContextMenuSelect(Item self, ScriptArgs args) {
			ContextMenuTriggerTests.log.Add("contextMenuSelect");
			return cancelMenu ? TriggerResult.Cancel : TriggerResult.Continue;
		}
	}
}
