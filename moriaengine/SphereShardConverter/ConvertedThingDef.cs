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
using System.IO;
using System.Text.RegularExpressions;
using SteamEngine.Common;

//
namespace SteamEngine.Converter {
	//	/**
	//	Hardcoded changes to converted scripts:
	//		1) The fishing pole is forced to be twohanded.
	//			(It's detected by checking if an item's layer is 2 and model is 0xdbf. 0xdc0 is a dupeitem of it and so will inherit its twohandedness.)
	//	
	//	*/
	//	
	public class ConvertedThingDef : ConvertedDef {
		protected PropsLine idLine;
		PropsLine defname1, defname2, dupeItemLine;
		//bool ownModel = false;
		bool hasNumericalHeader;
		int modelNum = -1;
		protected ConvertedThingDef modelDef;
		//bool isDupeItem = false;

		public Dictionary<string, ConvertedThingDef> byDefname = new Dictionary<string, ConvertedThingDef>(StringComparer.OrdinalIgnoreCase);
		public Dictionary<int, ConvertedThingDef> byModel = new Dictionary<int, ConvertedThingDef>();
		//#1587 - every def by the number in its archive header, dupes too: the id Sphere means by a def's name in a {a b} range
		protected Dictionary<int, ConvertedThingDef> byHeaderNumber;
		//#937 - the numbers used as a header so far, and which of the engine's own scripts' defs to keep
		protected Dictionary<string, ConvertedThingDef> byHeader;
		protected HashSet<string> handWritten;

		/// <summary>#1587 - the number in the archive's header, -1 if it had a name there.</summary>
		public int ArchiveHeaderNumber { get; private set; } = -1;

		/// <summary>#1587 - a name the engine knows this def by: its DEFNAME, or i_0x... for a numbered header.</summary>
		public string EngineDefname {
			get {
				if (this.defname1 != null) {
					return this.defname1.Value;
				}
				return this.headerName.StartsWith("0x", StringComparison.Ordinal) ? "i_" + this.headerName : this.headerName;
			}
		}

		public int Model {
			get {
				if (this.modelNum == -1) {
					if (this.modelDef != null) {
						return this.modelDef.Model;
					}
				} else {
					return this.modelNum;
				}
				this.Error(this.origData.HeaderLine, "ThingDef " + this.headerName + " has no model set...?");
				return -1;
			}
		}

		private static LineImplTask[] firstStageImpl = {
				//the engine's own AbstractDefTriggerGroupHolder.LoadScriptLine already
				//recognizes these field names directly (same mechanism wiring e_banker
				//onto bankers, #509) - a plain pass-through is correct, not a rename.
				//Convert/assign every TEVENTS field regardless of whether the referenced
				//trigger group exists yet (#551 decision #2) - a missing group just logs
				//a warning and no-ops, so this is deliberate future-proofing.
				new LineImplTask("event", WriteAsIsLine),
				new LineImplTask("events", WriteAsIsLine),
				new LineImplTask("tevent", WriteAsIsLine),
				new LineImplTask("tevents", WriteAsIsLine),
				new LineImplTask("speech", WriteAsIsLine),
				new LineImplTask("tspeech", HandleTSpeech),
				new LineImplTask("triggergroup", WriteAsIsLine),
				new LineImplTask("triggergroups", WriteAsIsLine),
				new LineImplTask("name", WriteInQuotes)
			};

		public ConvertedThingDef(PropsSection input, ConvertedFile convertedFile)
			: base(input, convertedFile) {
			this.firstStageImplementations.Add(firstStageImpl);
		}

		private static void WriteAsIsLine(ConvertedDef def, PropsLine line) {
			def.Set(line);
		}

		//#883 - double-clicking a banker talks to it here (#509), the realm bankers too
		private static void HandleTSpeech(ConvertedDef def, PropsLine line) {
			//#937 - five NPCs name a speech that's nowhere in the archive
			string[] names = line.Value.Split(',');
			if (Array.TrueForAll(names, ConvertedSpeech.IsDefined)) {
				def.Set(line);
			} else {
				foreach (string name in names) {
					def.Set(ConvertedSpeech.IsDefined(name) ? "TSPEECH" : "//TSPEECH", name.Trim(), line.Comment);
				}
			}
			if (string.Equals(line.Value.Trim(), "spk_banker_ok", StringComparison.OrdinalIgnoreCase)) {
				def.Set("TEVENTS", "e_banker", "");
			}
		}

		//#937 - an archive name that's nowhere in the archive, always meant gold
		private static readonly Dictionary<string, string> modelAliases =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
				{ "i_coin_gold", "i_gold" },
			};

		//#937 - a number used twice. Sphere redoes the def, keeping both names on it. Here the first section's def
		//would stay and the rest of the section be lost, so one that has a name of its own stands as a def of that
		//name, with the number as its model. Without a name it only repeats the number, and the later one counts.
		private void ResolveHeaderNumber() {
			if (this.IsDontDump) {
				return; //a mount's item, it won't be there to take the number
			}
			string ownName = (this.defname1 ?? this.defname2)?.Value;
			if (this.handWritten.Contains(this.headerName) || ((ownName != null) && this.handWritten.Contains(ownName))) {
				this.DontDump();
				return;
			}
			if (!this.headerName.StartsWith("0x", StringComparison.Ordinal)) {
				return;
			}
			ConvertedThingDef first;
			if (!this.byHeader.TryGetValue(this.headerName, out first)) {
				this.byHeader[this.headerName] = this;
				return;
			}
			string firstName = (first.defname1 ?? first.defname2)?.Value;
			if ((ownName != null) && !string.Equals(ownName, firstName, StringComparison.OrdinalIgnoreCase)) {
				this.Set("model", this.headerName, "");
				this.headerName = ownName;
				this.defname1 = null;
				this.defname2 = null;
				this.hasNumericalHeader = false;
				this.byDefname[ownName] = this;
			} else if (firstName != null) {
				this.DontDump();
			} else {
				first.DontDump();
				this.byHeader[this.headerName] = this;
			}
		}


		public override void FirstStage() {
			base.FirstStage();

			this.dupeItemLine = this.origData.TryPopPropsLine("dupeitem");
			if (this.byHeaderNumber != null) {
				try {
					if (ConvertTools.TryParseInt32(this.headerName, out int archiveNum)) {
						this.byHeaderNumber[archiveNum] = this;
						this.ArchiveHeaderNumber = archiveNum;
					}
				} catch (OverflowException) {
					//a header beyond int (0A2000EB0): the code below fails on it as before and the def is commented out
				}
			}
			if (this.dupeItemLine != null) {
				int headerNum;
				if (ConvertTools.TryParseInt32(this.headerName, out headerNum)) {
					this.headerName = "0x" + headerNum.ToString("x");
					this.modelNum = headerNum;
				}
				//#937 - DEFNAME of a dupe was lost, and everything that named it with it (i_rock_3)
				this.defname1 = this.origData.TryPopPropsLine("defname");
				if (this.defname1 != null) {
					this.byDefname[this.defname1.Value] = this;
				}
			} else {
				bool needsHeader = false;
				this.idLine = this.origData.TryPopPropsLine("id");

				int headerNum;
				if (ConvertTools.TryParseInt32(this.headerName, out headerNum)) {
					if (this.idLine != null) {//it does not mean model...
						needsHeader = true;
					} else {
						this.hasNumericalHeader = true;
						//ownModel = true;
						this.modelNum = headerNum;
						if (!this.byModel.ContainsKey(headerNum)) {
							this.byModel[headerNum] = this;
						}
						this.headerName = "0x" + headerNum.ToString("x");
					}
				} else {
					this.byDefname[this.headerName] = this;
				}

				this.defname1 = this.origData.TryPopPropsLine("defname");
				if (this.defname1 != null) {
					if (needsHeader) {
						this.headerName = this.defname1.Value;
						needsHeader = false;
					}
					this.byDefname[this.defname1.Value] = this;
				}

				this.defname2 = this.origData.TryPopPropsLine("defname2");
				if (this.defname2 != null) {
					if (needsHeader) {
						this.headerName = this.defname2.Value;
						needsHeader = false;
					}
					this.byDefname[this.defname2.Value] = this;
				}

				if (needsHeader) {
					//what now? :)
					this.headerName = "i_hadnodefname_0x" + headerNum.ToString("x");
					this.Info(this.origData.HeaderLine, "Has no defname except a number, and model defined elsewhere...");
				}
			}
			this.ResolveHeaderNumber();
		}

		public override void SecondStage() {
			base.SecondStage();
			if (this.idLine != null) {
				int idNum;
				if (ConvertTools.TryParseInt32(this.idLine.Value, out idNum)) {
					if (this.byModel.TryGetValue(idNum, out this.modelDef)) {
						this.Set("model", this.modelDef.PrettyDefname, this.idLine.Comment);
						//Info(idLine.line, "ID Written as "+modelDef.PrettyDefname);
					} else {
						this.Set("model", "0x" + idNum.ToString("x"), this.idLine.Comment);
						this.modelNum = idNum;
					}
				} else {
					string model = this.idLine.Value.Trim();
					if (modelAliases.TryGetValue(model, out string alias)) {
						model = alias;
					}
					this.byDefname.TryGetValue(model, out this.modelDef);
					if ((this is ConvertedItemDef) && (this.modelDef == null) && ConvertedConstants.IsUndefinedName(model) && !HandWrittenScripts.IsDefined(model)) {
						//#937 - nothing of that name to take the model from, and an item without one can't load
						this.Warning(this.idLine.Line, "Model '" + model + "' is not defined anywhere, commented out");
						this.DontDump();
					}
					//#763 - "ID={ i_chest_metal 1 i_chest_metal_brass 1 }" random lists need commas in LScript
					this.Set("model", ConvertedTemplateDef.FixRandomExpression(model), this.idLine.Comment);
				}
			}

			if (this.dupeItemLine != null) {
				int dupeItemNum;
				bool dupeItemSet = false;
				if (ConvertTools.TryParseInt32(this.dupeItemLine.Value, out dupeItemNum)) {
					ConvertedThingDef dupeItemDef;
					if (this.byModel.TryGetValue(dupeItemNum, out dupeItemDef)) {
						this.Set(this.dupeItemLine.Name, dupeItemDef.PrettyDefname, this.dupeItemLine.Comment);
						if ((dupeItemDef.headerType == "DoorDef") && (this.headerType == "ItemDef")) {
							this.headerType = "DoorDef"; //a door's other models are dupes, and an item made from one is a Door too
						}
						dupeItemSet = true;
						//Info(dupeItemLine.line, "DupeItem Written as "+dupeItemDef.PrettyDefname);
					}
				}
				if (!dupeItemSet) {
					MayBeHex_IgnorePoint(this, this.dupeItemLine);
				}
			}
		}

		public override void ThirdStage() {
			bool defnameWritten = false;
			if (this.defname1 != null) {
				if (!StringComparer.OrdinalIgnoreCase.Equals(this.headerName, this.defname1.Value)) {
					defnameWritten = true;
					this.Set(this.defname1);
				}
			}
			if (this.defname2 != null) {
				if (defnameWritten) {
					this.Warning(this.defname2.Line, "Defname2 ignored. In steamengine, defs can have mostly 1 alternative defname.");
				} else if (!StringComparer.OrdinalIgnoreCase.Equals(this.headerType, this.defname2.Value)) {
					this.Set("defname", this.defname2.Value, this.defname2.Comment);
				}
			}

			base.ThirdStage();

			TriggerSection createTrigger = this.origData.GetTrigger("create");
			if (createTrigger != null) {
				int lineNum = createTrigger.StartLine;
				using (StringReader reader = new StringReader(createTrigger.Code.ToString())) {
					string line;
					while ((line = reader.ReadLine()) != null) {
						//#700 - this used to break out of the WHOLE loop on any bare "item "/
						//"item="/"item(" line, guessing it was "probably" the start of a loot
						//section - but real loot sections live in a completely different
						//trigger (ON=@NPCRestock, confirmed via an archive-wide search: every
						//single "ITEM=" line actually found inside @Create across the whole
						//archive is the mount marker below, never a loot entry), so this never
						//had anything real to protect against and only ever misfired on real
						//content: a guard/NPC with BOTH a mount AND starting equipment (e.g.
						//c_vguard_rohan_hala_jezdec) had everything after "ITEM=i_npc_mount"
						//silently discarded - ring mail, helm, halberd, all of it - leaving the
						//spawned NPC naked. Now falls through to the normal per-line dispatch
						//below, same as any other line - see ProcessCreateTriggerLine's own
						//"item"/"tag.mount" cases for what actually happens with it.
						//#563 - itemnewbie lines (starting-equipment grants) are NOT the loot
						//section - a chardef often has several of these in a row (e.g. a
						//ranger's bow THEN its arrows), all of which need to reach
						//ProcessCreateTriggerLine, not just the first one
						lineNum++;
						//#656 - tagRE tried FIRST, not as a fallback: tagRE only ever matches a real
						//"tag(" / "tag." prefixed line, so trying it first never steals anything from
						//nameValueRE. The old fallback order was backwards for exactly the lines tagRE
						//is meant for - nameValueRE's separator is "=" OR any whitespace, so a tag-call
						//line with a trailing inline comment (e.g. "tag(resist_bleed,300)  //krvaci", a
						//near-universal archive convention) satisfies nameValueRE at the whitespace
						//before "//" first, swallowing the entire "tag(resist_bleed,300)" call as one
						//opaque name with an empty value - silently dropping the tag with no warning,
						//before tagRE ever got a chance to parse it correctly.
						Match m = tagRE.Match(line);
						if (m.Success) {
							this.ProcessCreateTriggerLine("tag."+m.Groups["name"].Value.ToLowerInvariant(),
								m.Groups["value"].Value, m.Groups["comment"].Value, lineNum);
						} else {
							m = nameValueRE.Match(line);
							if (m.Success) {
								this.ProcessCreateTriggerLine(m.Groups["name"].Value.ToLowerInvariant(),
									m.Groups["value"].Value, m.Groups["comment"].Value, lineNum);
							} //else ignore (?)
						}
					}
				}

				//#667-adjacent - this engine's own LScript interpreter can execute a SIMPLE
				//ON=@X trigger body directly at runtime (confirmed: moriaengine's own race-
				//selection dialog is wired up via exactly "on=@dclick / src.Dialog(
				//d_raceclassentry)"), but this converter had no mechanism at all to emit ANY
				//trigger's body except @Create's, which is read above and fully consumed into
				//specific fields line by line - never written back out verbatim.
				//
				//Deliberately keyed by DEFNAME, not just trigger name - a blanket "pass
				//through every @dclick body found" would ALSO resurrect e.g. aldaron.scp's
				//i_shooter_medkit, whose @dclick body uses real if/endif control flow and
				//<src.flags> bracket expansion this engine's own LScript support has no
				//"if"/"endif" handling for at all (confirmed: grep GameCore/LScript/ for
				//either keyword finds nothing) - dumping that verbatim would very likely
				//reintroduce a real boot/parse error, not fix anything. Add a defname here
				//ONLY after confirming its specific trigger body is simple enough for this
				//engine to actually run (plain single-statement calls like src.Dialog(...),
				//not conditionals/loops/bracket-macro control flow).
				string[] passthroughNames;
				if (passthroughTriggers.TryGetValue(this.PrettyDefname, out passthroughNames)) {
					foreach (string passthroughName in passthroughNames) {
						TriggerSection section = this.origData.GetTrigger(passthroughName);
						if (section != null) {
							this.EmitVerbatimTrigger(passthroughName, section);
						}
					}
				}
			}
		}

		//defname -> trigger names this engine's LScript support can actually run, verified
		//simple enough case by case - see the long comment above. The #667 race-class stone,
		//and (#808) the NPCs whose @NPCRefuseItem is a plain SAY("...") + return 1 - run by
		//NPC.GiveItem when an item given to them is turned down. Not the 4 with a bareword
		//"SAY text !!!" body (questy/kvest0001NPC, kvest0002NPC, npc_minas_tirith) - LScript
		//can't parse those; they get the generic refusal message.
		private static readonly Dictionary<string, string[]> passthroughTriggers =
			new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase) {
				{ "i_stone_raceclass", new[] { "dclick" } },
				{ "c_namestek_valky_g", new[] { "npcrefuseitem" } },
				{ "c_namestek_valky_m", new[] { "npcrefuseitem" } },
				{ "C_m_GUARD_ent1", new[] { "npcrefuseitem" } },
				{ "C_f_GUARD_ent2", new[] { "npcrefuseitem" } },
				{ "c_ocs_guard_npc_killer", new[] { "npcrefuseitem" } }
			};

		private void EmitVerbatimTrigger(string triggerName, TriggerSection section) {
			this.writtenData.Add("");
			this.writtenData.Add("ON=@" + triggerName);
			using (StringReader reader = new StringReader(section.Code.ToString())) {
				string line;
				while ((line = reader.ReadLine()) != null) {
					string trimmed = line.Trim();
					if (trimmed.Length > 0) {
						this.writtenData.Add(trimmed);
					}
				}
			}
		}

		private static readonly Regex nameValueRE = new Regex(@"^\s*(?<name>.*?)((\s*=\s*)|(\s+))(?<value>.*?)\s*(//(?<comment>.*))?$",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

		private static Regex tagRE = new Regex(@"^tag((\.)|(\())(?<name>.+?)\s*((=)|(,))\s*(?<value>.+?)\s*\)?\s*(//(?<comment>.*))?$",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

		protected virtual void ProcessCreateTriggerLine(string name, string value, string comment, int lineNum) {
			switch (name) {
				case "color":
					//#828 - a color constant the archive never defines (the 36 teachers' "color_human")
					//is just 0 in Sphere, but here it failed to parse every time the def was instantiated
					if (ConvertedConstants.IsUndefinedName(value)) {
						this.Warning(lineNum, "Color '" + value.Trim() + "' is not defined anywhere in the archive - commented out");
						this.Set("//Color", value.Trim(), comment + " not defined in the archive, commented out by Converter");
						break;
					}
					//#763 - Sphere's "{ colors_white 9 color_gray_lt 1 }" is whitespace-separated, but
					//in LScript "name value" is an assignment, so the list collapsed into one element
					//and failed to parse the first time the def was instantiated. Commas fix it.
					this.Set("Color", ConvertedTemplateDef.FixRandomExpression(value), comment);
					break;
			}
		}

		internal bool HasDefname2(string name) {
			return (this.defname1 != null) && (this.defname2 != null) && string.Equals(this.defname2.Value, name, StringComparison.OrdinalIgnoreCase);
		}

		public string PrettyDefname {
			get {
				if (!this.hasNumericalHeader) {
					return this.headerName;
				}
				if (this.defname1 != null) {
					return this.defname1.Value;
				}
				if (this.defname2 != null) {
					return this.defname2.Value;
				}

				//it's numeric, so...
				return "0x" + ConvertTools.ParseInt64(this.headerName).ToString("x");
			}
		}
	}
}