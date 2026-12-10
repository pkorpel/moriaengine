using System;
using System.Collections.Generic;
using SteamEngine.Common;

namespace SteamEngine.CompiledScripts {

	/// <summary>Deterministic gump and picture-menu adapters for the protocol tests.</summary>
	public static class MenuStyleTestHelpers {
		// Counts callbacks on this player's menu so duplicate responses can be detected.
		private static readonly TagKey answerCountTK = TagKey.Acquire("_menuStyleTestAnswerCount_");
		// Stores this player's last selection or cancellation for test-side assertions.
		private static readonly TagKey answerTK = TagKey.Acquire("_menuStyleTestAnswer_");

		/// <summary>Shows a fixed two-row menu through the player's current menu style.</summary>
		[SteamFunction]
		public static void TestMenuStyleShow(Player self) {
			self.SetTag(answerCountTK, 0);
			self.SetTag(answerTK, "none");
			var rows = new List<PictureMenuRow> {
				new PictureMenuRow(0x2120, "Alpha"),
				new PictureMenuRow(0x20df, "Beta")
			};
			MenuStyles.Show(self, SingletonScript<D_MenuStyleTest>.Instance, new DialogArgs(), "Menu Style Test", rows,
				index => Record(self, "choice=" + (index + 1)),
				() => Record(self, "cancel"));
			Console.WriteLine("MENU_STYLE_SHOW: ready");
		}

		/// <summary>Reports the player's current style and the last menu callback result.</summary>
		[SteamFunction]
		public static void TestMenuStyleReport(Player self) {
			int count = self.GetTag(answerCountTK) is int value ? value : 0;
			string answer = self.GetTag(answerTK) as string ?? "none";
			Console.WriteLine("MENU_STYLE_REPORT: style=" + MenuStyles.Of(self) + " count=" + count + " result=" + answer);
		}

		/// <summary>Records one selected or cancelled response for the test character.</summary>
		internal static void Record(Player self, string answer) {
			int count = self.GetTag(answerCountTK) is int value ? value : 0;
			self.SetTag(answerCountTK, count + 1);
			self.SetTag(answerTK, answer);
		}
	}

	/// <summary>Small test dialog with the same choices as the paired picture-menu rows.</summary>
	public class D_MenuStyleTest : CompiledGumpDef {
		/// <summary>Draws a heading, cancel control and the two deterministic choices.</summary>
		public override void Construct(Thing focus, AbstractCharacter sendTo, DialogArgs args) {
			this.ResizePic(0, 0, 5054, 240, 150);
			this.TextA(20, 15, 0x34, "Menu Style Test");
			this.Button(20, 45, 4005, 4007, true, 0, 0);
			this.TextA(55, 45, 0x34, "Cancel");
			this.Button(20, 80, 4005, 4007, true, 0, 1);
			this.TextA(55, 80, 0x34, "Alpha");
			this.Button(20, 110, 4005, 4007, true, 0, 2);
			this.TextA(55, 110, 0x34, "Beta");
		}

		/// <summary>Records a gump choice or cancellation against the character who received it.</summary>
		public override void OnResponse(Gump gi, GumpResponse gr, DialogArgs args) {
			MenuStyleTestHelpers.Record((Player) gi.Cont,
				gr.PressedButton == 0 ? "cancel" : "choice=" + gr.PressedButton);
		}
	}
}
