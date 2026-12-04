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
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using SteamEngine.Common;

namespace SteamEngine.Converter {
	public class ConvertedTemplateDef : ConvertedDef {

		bool hasNumericDefname;

		public ConvertedTemplateDef(PropsSection input, ConvertedFile convertedFile)
			: base(input, convertedFile) {

			this.headerType = "TemplateDef";
		}

		public override void FirstStage() {
			int defnum;
			if (ConvertTools.TryParseInt32(this.headerName, out defnum)) {
				this.headerName = "td_0x" + defnum.ToString("x");
				this.hasNumericDefname = true;
			}
		}

		public override void SecondStage() {
			StringWriter writer = new StringWriter();
			StringReader reader = new StringReader(this.origData.GetTrigger(0).Code.ToString());
			string line;
			int linenum = this.origData.HeaderLine;
			while ((line = reader.ReadLine()) != null) {
				linenum++;
				Match m = LocStringCollection.valueRE.Match(line);
				if (m.Success) {
					GroupCollection gc = m.Groups;
					string name = gc["name"].Value;
					string value = gc["value"].Value;
					string comment = gc["comment"].Value;

					switch (name.ToLowerInvariant()) {
						case "defname":
							if (this.hasNumericDefname) {
								this.Info(linenum, "Ignoring the numeric defname of TemplateDef '" + value + "'.");
								this.headerName = value;
								//origData.headerComment = origData.headerComment+" // "+comment;
							} else {
								this.Set(name, value, comment);
							}
							break;
						case "category":
						case "subsection":
						case "description":
							this.Set(name, value, comment);
							break;
						default:
							writer.WriteLine(line);
							break;

					}
					//writer.WriteLine();
				} else {
					writer.WriteLine(line);
				}
			}

			reader = new StringReader(writer.GetStringBuilder().ToString());
			writer = new StringWriter();
			while ((line = reader.ReadLine()) != null) {
				Match m = LocStringCollection.valueRE.Match(line);
				if (m.Success) {
					GroupCollection gc = m.Groups;
					string name = gc["name"].Value;
					string value = gc["value"].Value;
					string comment = gc["comment"].Value;

					switch (name.ToLowerInvariant()) {
						case "item":
						case "itemnewbie":
						case "buy":
						case "sell":

							//#937 - a comma is missing from the archive's "i_sewing_kit{3 5}"
							this.Set(name, FixTwoEntryLists(ItemIdsAsDefnames(FixRandomExpression(Regex.Replace(value, @"(?<=\w)\s*{", ",{")))), comment);
							break;
					}
				}
			}
		}

		/// <summary>Writes the brace lists of a value as LScript reads them: <see cref="NormalizeBraceLists"/>, then
		/// <see cref="FixShortRandomLists"/>. Item lists and constants also go through <see cref="FixTwoEntryLists"/> once
		/// every def is known.</summary>
		internal static string FixRandomExpression(string input) {
			return FixShortRandomLists(NormalizeBraceLists(input));
		}

		/// <summary>Writes every brace list in a value, nested lists included, with ", " between its entries and no space
		/// inside the braces. Sphere takes a space or a comma between entries; LScript reads "name value" as an assignment
		/// (#763), so the entries need commas. Parenthesised parts, quoted text and the comment stay as they are:
		/// <code>
		/// { colors_white 9 color_gray_lt 1 }          is written as  {colors_white, 9, color_gray_lt, 1}
		/// {{0756, 0759} 4 {075f, 0762} 5}             is written as  {{0756, 0759}, 4, {075f, 0762}, 5}
		/// {323, 1 {553, 555} 6 {953, 956} 5}          is written as  {323, 1, {553, 555}, 6, {953, 956}, 5}
		/// { i_dagger, 12, i_kryss, 4 }                is written as  {i_dagger, 12, i_kryss, 4}
		/// {0, (COLOR_DYE_HIGH - 1)} // shirt color    stays          {0, (COLOR_DYE_HIGH - 1)} // shirt color
		/// </code></summary>
		internal static string NormalizeBraceLists(string input) {
			int commentAt = input.IndexOf("//", StringComparison.Ordinal);
			string code = (commentAt < 0) ? input : input.Substring(0, commentAt);
			if ((code.IndexOf('"') >= 0) || (code.IndexOf('{') < 0)) {
				return input;
			}
			StringBuilder sb = new StringBuilder(code.Length);
			int braces = 0, parens = 0;
			for (int i = 0; i < code.Length; i++) {
				char c = code[i];
				if ((braces > 0) && (parens == 0) && IsListSeparator(c)) {
					//a run of spaces and commas between two entries becomes one ", "
					int end = i;
					bool hasComma = false;
					while ((end < code.Length) && IsListSeparator(code[end])) {
						hasComma |= (code[end] == ',');
						end++;
					}
					char prev = (sb.Length > 0) ? sb[sb.Length - 1] : '\0';
					if ((prev == '{') || (end == code.Length) || (code[end] == '}')) {
						//nothing just inside the braces
					} else if (hasComma || (IsEntryEnd(prev) && IsEntryStart(code, end))) {
						sb.Append(", ");
					} else {
						sb.Append(code, i, end - i); //spaces around an operator, "a + 1"
					}
					i = end - 1;
					continue;
				}
				switch (c) {
					case '{': braces++; break;
					case '}': braces--; break;
					case '(': parens++; break;
					case ')': parens--; break;
				}
				sb.Append(c);
			}
			return (commentAt < 0) ? sb.ToString() : sb.ToString() + input.Substring(commentAt);
		}

		private static bool IsListSeparator(char c) {
			return (c == ',') || char.IsWhiteSpace(c);
		}

		private static bool IsEntryEnd(char c) {
			return char.IsLetterOrDigit(c) || (c == '_') || (c == '}') || (c == ')');
		}

		//a minus starts an entry only as a number's sign: "{-6000 -2001}"
		private static bool IsEntryStart(string code, int at) {
			char c = code[at];
			if (c == '-') {
				return (at + 1 < code.Length) && char.IsDigit(code[at + 1]);
			}
			return char.IsLetterOrDigit(c) || (c == '_') || (c == '{') || (c == '(');
		}

		private static readonly Regex weightedListRE = new Regex(@"(?<!,\s*){(?<list>[^{}]*)}", RegexOptions.CultureInvariant); //not an amount: "i_gold,{...}"
		private static readonly Regex itemIdRE = new Regex(@"^0[0-9a-fA-F]+$", RegexOptions.CultureInvariant);

		/// <summary>In an item list's weighted pick (four entries or more), a number in a value's place is the item def with
		/// that id, written by its name; a range or a single entry is left alone. Sphere reads such a number as the def, LScript
		/// as a number:
		/// <code>
		/// {i_leather_tunic, 1, 013cf, 1, 013d1, 1, 013d3, 1}   is written as   {i_leather_tunic, 1, i_0x13cf, 1, i_0x13d1, 1, i_0x13d3, 1}
		/// </code></summary>
		private static string ItemIdsAsDefnames(string input) {
			if (input.IndexOf('"') >= 0) {
				return input;
			}
			return weightedListRE.Replace(input, m => {
				string[] parts = m.Groups["list"].Value.Split(',');
				if (parts.Length < 4) {
					return m.Value; //a range, or one entry
				}
				for (int i = 0; i < parts.Length; i += 2) {
					string part = parts[i].Trim();
					if (itemIdRE.IsMatch(part)) {
						int id = int.Parse(part, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
						parts[i] = parts[i].Replace(part, "i_0x" + id.ToString("x", CultureInfo.InvariantCulture));
					}
				}
				return "{" + string.Join(",", parts) + "}";
			});
		}

		private static readonly Regex randBracesRE = new Regex(@"\bRAND\s*{(?<max>[^{}]+)}",
			RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
		private static readonly Regex oneEntryRE = new Regex(@"{\s*(?<entry>[a-zA-Z0-9_]+)\s*}", RegexOptions.CultureInvariant);
		private static readonly Regex twoEntriesRE = new Regex(@"{\s*(?<first>[a-zA-Z_][a-zA-Z0-9_]*)\s*,\s*(?<second>[a-zA-Z0-9_]+)\s*}",
			RegexOptions.CultureInvariant);
		private static readonly Regex numberRE = new Regex(@"^[0-9][0-9a-fA-F]*$", RegexOptions.CultureInvariant);
		private static readonly Regex trailingSemicolonRE = new Regex(@"}\s*;\s*$", RegexOptions.CultureInvariant); //on the code before any comment

		/// <summary>Rewrites the brace forms Sphere reads the same way whatever the names are. Quoted text and the comment
		/// stay as they are:
		/// <code>
		/// {i_arrow}                                       is written as   i_arrow
		/// {random_clothing, 1, random_jewelry, 1};        is written as   {random_clothing, 1, random_jewelry, 1}
		/// 08000|RAND{COLOR_DYE_HIGH} // shirt color       is written as   08000|{0, (COLOR_DYE_HIGH - 1)} // shirt color
		/// </code>
		/// Sphere's RAND needs parentheses, so on Erebor "RAND{x}" was an undefined name worth 0 and every ratman's shirt
		/// was 08000. This writes what RAND(x) gives, 0 to x - 1, as the "shirt color" comment asks (design decisions
		/// log, #1587). Two-entry lists need to know the defs: <see cref="FixTwoEntryLists"/>.</summary>
		private static string FixShortRandomLists(string input) {
			int commentAt = input.IndexOf("//", StringComparison.Ordinal);
			string code = (commentAt < 0) ? input : input.Substring(0, commentAt);
			if (code.IndexOf('"') >= 0) {
				return input;
			}
			code = trailingSemicolonRE.Replace(code, "}");
			code = randBracesRE.Replace(code, m => "{0, (" + m.Groups["max"].Value.Trim() + " - 1)}");
			code = oneEntryRE.Replace(code, m => m.Groups["entry"].Value);
			return (commentAt < 0) ? code : code + input.Substring(commentAt);
		}

		/// <summary>Rewrites two-entry brace lists of item defs, run once every item def is known (the second stage), on
		/// item lists and constants. In Sphere a two-entry list is always a range: of numbers, or of the ids of the item defs
		/// named. LScript rolls a range only of numbers. A range of two item defs is written as a weighted list of every item
		/// def whose archive header number lies between them, each 1; a list of an item def and a number is written as the
		/// item def; any other two-entry list, such as two constants, stays as it is:
		/// <code>
		/// {i_rock_plain, i_rock_plain_x}   is written as   {i_rock_plain, 1, i_0x1364, 1, i_0x1365, 1, i_0x1366, 1, i_rock_2, 1, i_rock_3, 1, i_0x1369, 1, i_0x136a, 1, i_0x136b, 1, i_rock_7, 1, i_rock_plain_x, 1}
		/// {i_sash, 1}                      is written as   i_sash
		/// {0772, 0774}                     stays           {0772, 0774}
		/// </code>
		/// On Erebor, "{i_sash 1}" (random_belts, random_cloaks, random_spellbooks) ranged from i_sash's resource id, a
		/// negative number, to 1 and gave no usable item. This writes the item, the one entry the list was written with
		/// (design decisions log, #1587).</summary>
		internal static string FixTwoEntryLists(string input) {
			int commentAt = input.IndexOf("//", StringComparison.Ordinal);
			string code = (commentAt < 0) ? input : input.Substring(0, commentAt);
			if (code.IndexOf('"') >= 0) {
				return input;
			}
			code = twoEntriesRE.Replace(code, m => {
				string first = m.Groups["first"].Value, second = m.Groups["second"].Value;
				ConvertedItemDef.itemsByDefname.TryGetValue(first, out ConvertedThingDef firstDef);
				if (numberRE.IsMatch(second) && ((firstDef != null) || HandWrittenScripts.Items.Contains(first))) {
					return (firstDef != null) ? firstDef.EngineDefname : first; //the engine's own scripts can define it (i_spellbook)
				}
				if ((firstDef == null) || !ConvertedItemDef.itemsByDefname.TryGetValue(second, out ConvertedThingDef secondDef)
						|| (firstDef.ArchiveHeaderNumber < 0) || (secondDef.ArchiveHeaderNumber < 0)) {
					return m.Value;
				}
				int from = Math.Min(firstDef.ArchiveHeaderNumber, secondDef.ArchiveHeaderNumber);
				int to = Math.Max(firstDef.ArchiveHeaderNumber, secondDef.ArchiveHeaderNumber);
				List<string> entries = new List<string>();
				for (int id = from; id <= to; id++) {
					if (ConvertedItemDef.itemsByHeaderNumber.TryGetValue(id, out ConvertedThingDef def)) {
						entries.Add(def.EngineDefname + ", 1");
					}
				}
				return "{" + string.Join(", ", entries) + "}";
			});
			return (commentAt < 0) ? code : code + input.Substring(commentAt);
		}
	}
}