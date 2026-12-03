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
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Reflection;
using SteamEngine.Common;
using SteamEngine.Communication.TCP;
using SteamEngine.Networking;
using SteamEngine.Orchestration;
using SteamEngine.Persistence;
using SteamEngine.UoData;

namespace SteamEngine {
	public interface ISrc {
		byte Plevel { get; }
		byte MaxPlevel { get; }
		void WriteLine(string line);
		AbstractAccount Account { get; }
		Language Language { get; }
	}

	public class Globals : PluginHolder {
		//The minimum and maximum ranges that a client can get packets within
		public const int MaxUpdateRange = 18;
		public const int MaxUpdateRangeSquared = MaxUpdateRange * MaxUpdateRange;
		public const int MinUpdateRange = 5;
		[SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Member")]
		public const int defaultWarningLevel = 4;

		// Bump whenever a save-file-breaking change is made to the persistence format, so
		// future loads can detect and react to old/new data instead of guessing via optional
		// field lookups alone.
		public const int CurrentSaveFormatVersion = 1;

		public static int Port => Configuration.Listener.game;
		public static string ServerName => Configuration.Shard.name;

		public override string Name {
			get => ServerName;
			set => throw new SEException("Can't set server name directly. It's read from steamengine.ini");
		}

		public static string AdminEmail => Configuration.Shard.adminEmail;
		public static string CommandPrefix => Configuration.Commands.commandPrefix;
		public static string AlternateCommandPrefix => Configuration.Commands.alternateCommandPrefix;

		/// <summary>Initial language for a connection, until that client sends a language choice.</summary>
		public static Language DefaultLanguage => Configuration.ClientText.defaultLanguage;
		public static string LogPath => Configuration.LogPath;
		public static bool LogToFiles => Configuration.Logging.LogToFiles;
		public static string SavePath => Configuration.SavePath;
		public static string MulPath => Configuration.UoData.MulPath;
		public static string DocsPath => Configuration.DocsPath;

		private static readonly string scriptsPath = Path.GetFullPath("./scripts/");
		public static string ScriptsPath {
			get { return scriptsPath; }
		}

		private static bool logToConsole;
		public static bool LogToConsole {
			get { return logToConsole; }
			set { logToConsole = value; }
		}

		public static byte MaximalPlevel => Configuration.Privileges.maximalPlevel;
		public static int PlevelOfGM => Configuration.Privileges.plevelOfGM;
		public static int PlevelForLscriptCommands => Configuration.Privileges.plevelForLscriptCommands;
		public static bool AllowUnencryptedClients => Configuration.ClientEncryption.allowUnencryptedClients;
		public static int ReachRange => Configuration.Reach.reachRange;
		public static int SquaredReachRange => Configuration.Reach.SquaredReachRange;
		public static int DefaultAsciiMessageColor => Configuration.ClientText.serverMessageColor;
		public static int DefaultUnicodeMessageColor => Configuration.ClientText.defaultUnicodeMessageColor;
		public static bool UseMap => Configuration.UoData.UseMap;
		public static bool GenerateMissingDefs => Configuration.UoData.GenerateMissingDefs;
		public static bool UseMultiItems => Configuration.UoData.UseMultiItems;
		public static bool FlipDroppedItems => Configuration.ItemDrop.flipDroppedItems;

		/// <summary>#1173 - minutes between the automatic world saves (scripts/Basic/PeriodicSave.scp), 0 = none.</summary>
		public static int AutosaveMinutes => Configuration.WorldSave.AutosaveIntervalMinutes;

		public static bool ReadBodyDefs => Configuration.UoData.ReadBodyDefs;
		public static bool SendTileDataSpam => Configuration.Tracing.sendTileDataSpam;
		public static bool FastStartUp => Configuration.Boot.fastStartUp;
		public static bool ParallelStartUp => Configuration.Boot.parallelStartUp;
		public static bool NetSyncingTracingOn => Configuration.Tracing.netSyncingTracingOn;
		public static bool MapTracingOn => Configuration.Tracing.mapTracingOn;
		public static bool WriteMulDocsFiles => Configuration.UoData.WriteMulDocsFiles;
		public static bool ResolveEverythingAtStart => Configuration.ScriptLoading.resolveEverythingAtStart;

		/// <summary>Controls account auto-creation for this process without rewriting the INI.</summary>
		public static bool AutoAccountCreation {
			get => Configuration.Login.autoAccountCreation;
			set => Configuration.Login.autoAccountCreation = value;
		}

		public static bool BlockOSI3DClient => Configuration.Login.blockOSI3DClient;
		public static int MaxConnections => Configuration.Login.maxConnections;
		public static int SpeechDistance => Configuration.Speech.speechDistance;
		public static int EmoteDistance => Configuration.Speech.emoteDistance;
		public static int WhisperDistance => Configuration.Speech.whisperDistance;
		public static int YellDistance => Configuration.Speech.yellDistance;
		public static int LoginFlags => Configuration.ClientFeatures.LoginFlags;
		public static int FeaturesFlags => Configuration.ClientFeatures.FeaturesFlags;
		public static int DefaultItemModel => Configuration.ScriptLoading.defaultItemModel;
		public static int DefaultCharModel => Configuration.ScriptLoading.defaultCharModel;
		public static bool HashPasswords => Configuration.AccountPasswords.hashPasswords;
		public static bool ScriptFloats => Configuration.LScript.scriptFloats;
		public static bool UseAosToolTips => Configuration.ClientFeatures.useAosToolTips;

		private static TagHolder lastNew;
		/// <summary>The last new item or character or memory or whatever created.</summary>
		public static TagHolder LastNew {
			get { return lastNew; }
			internal set { lastNew = value; }
		}

		private static AbstractCharacter lastNewChar;
		/// <summary>The last new Character created.</summary>
		public static AbstractCharacter LastNewChar {
			get { return lastNewChar; }
			internal set { lastNewChar = value; }
		}

		private static AbstractItem lastNewItem;
		/// <summary>The last new Item created.</summary>
		public static AbstractItem LastNewItem {
			get { return lastNewItem; }
			internal set { lastNewItem = value; }
		}

		/// <summary>The source of the current action.</summary>
		private static ISrc src;
		public static ISrc Src {
			get {
				return src;
			}
		}

		public static AbstractCharacter SrcCharacter {
			get {
				return src as AbstractCharacter;
			}
		}

		public static AbstractAccount SrcAccount {
			get {
				if (src != null) {
					return src.Account;
				}
				return null;
			}
		}

		public static Language SrcLanguage {
			get {
				if (src != null) {
					return src.Language;
				}
				return Language.Default;
			}
		}

		public static GameState SrcGameState {
			get {
				AbstractCharacter ch = src as AbstractCharacter;
				if (ch != null) {
					return ch.GameState;
				}
				return null;
			}
		}

		public static TcpConnection<GameState> SrcTcpConnection {
			get {
				AbstractCharacter ch = src as AbstractCharacter;
				if (ch != null) {
					return ch.GameState?.Conn; //#1156 - a src with no client (logged out, or an NPC) has no GameState
				}
				return null;
			}
		}

		public static void SrcWriteLine(string str) {
			if (src != null) {
				src.WriteLine(str);
			}
		}

		internal static void SetSrc(ISrc newSrc) {
			src = newSrc;
		}

		//public static Conn srcConn = null;


		/*
		 * Field: dice
		 * Call dice.Next(int min, int max) to generate a random number.
		 */
		[SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Member")]
		[SuppressMessage("Microsoft.Security", "CA2104:DoNotDeclareReadOnlyMutableReferenceTypes")]
		public static readonly Random dice = new Random();

		private static Globals instance = new Globals();
		public static Globals Instance {
			get {
				return instance;
			}
		}

		/// <summary>
		/// Which source(s) a purchase draws gold from. Deliberately NOT an .ini setting - .ini
		/// only loads once at process start (see Globals' own one-shot static-init constraint),
		/// so a GM could never change this without a restart. Backed by a tag on Instance
		/// instead: tags already auto-persist through the normal save/load cycle and are already
		/// editable live via the D_Info dialog on Globals.Instance - no new settings
		/// infrastructure needed. Intended as the template for any future "change this live,
		/// no restart" setting, not a one-off.
		/// </summary>
		public enum PaymentSourceMode {
			/// <summary>Pay with gold on hand (backpack) first; draw from the bank only if that's not enough.</summary>
			BackpackFirst,
			/// <summary>Always pay from the bank balance, regardless of gold carried on hand.</summary>
			BankOnly
		}

		private static readonly TagKey paymentSourceTK = TagKey.Acquire("_payment_source_");

		public static PaymentSourceMode PaymentSource {
			get {
				object tag = Instance.GetTag(paymentSourceTK);
				if (tag is PaymentSourceMode mode) {
					return mode;
				}
				return PaymentSourceMode.BackpackFirst;
			}
			set {
				Instance.SetTag(paymentSourceTK, value);
			}
		}

		private Globals() {
		}

		// The orchestrator validates and reports the file at startup; until then, a file that can't be applied gives
		// the defaults.
		static Globals() {
			try {
				ApplyConfiguration(GlobalsConfiguration.ReadWithoutSaving("steamengine.ini"));
			} catch (Exception e) {
				Logger.WriteDebug("Using default settings until steamengine.ini is loaded: " + e.Message);
				ApplyConfiguration(GlobalsConfiguration.Defaults);
			}
		}

		/// <summary>The process settings used by the legacy getters.</summary>
		internal static GlobalsConfiguration Configuration { get; private set; }

		/// <summary>Publishes the process settings and seeds the runtime-adjustable subsystems.</summary>
		internal static void ApplyConfiguration(GlobalsConfiguration config) {
			Configuration = config;
			Regions.ActivityGrid.AwakeSeconds = config.NpcActivity.npcAreaAwakeSeconds;
			PerfCounters.Enabled = config.Performance.perfCounters;
		}

		//public static readonly string version="1.0.0"; 
		private static string version;
		public static string Version {
			get {
				if (version == null) {
					version = GetVersion();
				}
				return version;
			}
		}

		private static string GetVersion() {
			return Assembly.GetExecutingAssembly().GetName().Version.ToString();
		}

		private static readonly DateTime startedAt = DateTime.Now;
		public static TimeSpan TimeUp {
			get {
				return DateTime.Now - startedAt;
			}
		}

		//public static bool ShowCoreExceptions {
		//    get { return Logger.showCoreExceptions; }
		//    set { Logger.showCoreExceptions = value; }
		//}

		public static int StatClients {
			get {
				return GameServer.AllClients.Count;
			}
		}

		public static int StatItems {
			get {
				return AbstractItem.Instances;
			}
		}

		public static int StatChars {
			get {
				return AbstractCharacter.Instances;
			}
		}

		//internal static IPAddress[] ips;

		//public string IP {
		//    get {
		//        return Tools.ObjToString(ips);
		//    }
		//}

		/// <summary>#1173 - .exit and the console's exit: the world is saved first. A save that fails only warns,
		/// the server goes down anyway. ExitNoSave is the way down without a save.</summary>
		public static void Exit() {
			Commands.AuthorizeAnywhereThrow("Exit");
			MainClass.SaveAndExit();
		}

		public static void ExitNoSave() {
			Commands.AuthorizeAnywhereThrow("ExitNoSave");
			Logger.WriteWarning("Exiting without saving the world, as asked (.exitnosave).");
			MainClass.ExitWithoutSave();
		}

		public static void SetConsoleTitle(string title) {
			Console.WriteLine("Reseting console title to '" + title + "'" + LogStr.Title(title));
		}

		public static void Save() {
			TrySave();
		}

		/// <summary>Saves the world; false when the save failed (WorldSaver has logged why).</summary>
		public static bool TrySave() {
			Sanity.IfTrueThrow(!RunLevelManager.IsRunning, "!RunLevelManager.IsRunning @ Save()");

			//Packets.NetState.ProcessAll();
			SyncQueue.ProcessAll();

			PauseServerTime();
			try {
				return WorldSaver.Save();
			} finally {
				UnPauseServerTime();
			}
		}

		/// <summary>#1209 - the autosave: the world is held only while it's formatted into memory, the files are written on a
		/// worker thread meanwhile, and @afterSave runs once they are. False only when the formatting failed.</summary>
		public static bool SaveInBackground() {
			Sanity.IfTrueThrow(!RunLevelManager.IsRunning, "!RunLevelManager.IsRunning @ SaveInBackground()");
			SyncQueue.ProcessAll();
			PauseServerTime();
			try {
				return WorldSaver.SaveInBackground();
			} finally {
				UnPauseServerTime();
			}
		}

		public static void G() {
			MainClass.CollectGarbage();
		}

		public static void Recompile() {
			//forced complete recompiling
			MainClass.RecompileScripts();//can block for some time
		}

		public static void Resync() {
			if (!MainClass.TryResyncCompiledScripts()) {//can block for some time
				ScriptLoader.Resync();
				MainClass.CollectGarbage();
			}
		}

		public static void R() {
			Resync();
		}

		public static Type Type(string typename) {
			//global type, you can actually get any type with this
			return System.Type.GetType(typename, true, true);//true for case insensitive
		}

		public static Type SE(string typename) {
			//Console.WriteLine("type: "+Type.GetType("SteamEngine."+typename));
			return System.Type.GetType("SteamEngine." + typename, true, true);
		}

		//sphere compatibility
		public static Type AccMgr() {
			return typeof(AbstractAccount);
		}

		public static AbstractAccount FindAccount(string name) {
			return AbstractAccount.GetByName(name);
		}

		public static string Hex(int numb) {
			return "0x" + Convert.ToString(numb, 16);
		}

		public static string Dec(int numb) {
			return Convert.ToString(numb, 10);
		}

		public static void B(string msg) {
			PacketSequences.BroadCast(msg);
		}

		public static void SysMessage(object o) {
			Console.WriteLine(Tools.ObjToString(o));
		}

		public static void Log(object o) {
			Console.WriteLine(Tools.ObjToString(o));
		}

		public override string ToString() {
			return ServerName;
		}

		internal static void ClearAll() {
			instance = new Globals();
		}

		internal static void SaveGlobals(SaveStream output) {
			Logger.WriteDebug("Saving globals.");
			output.WriteComment("globals");
			output.WriteLine();
			output.WriteSection("Globals", ServerName.Replace(' ', '_'));//the header name is in fact ignored
			output.WriteValue("saveFormatVersion", CurrentSaveFormatVersion);
			output.WriteValue("time", TimeInTicks);
			instance.Save(output);
			output.WriteLine();
			ObjectSaver.FlushCache(output);
			AbstractDef.SaveAll(output);
		}

		internal static void LoadGlobals(PropsSection input) {
			//Console.WriteLine("["+input.headerType+" "+input.headerName+"]");
			PropsLine versionLine = input.TryPopPropsLine("saveFormatVersion");
			int loadedSaveFormatVersion = 0; //0 = pre-versioning saves (every save before this field existed)
			if ((versionLine != null) && ConvertTools.TryParseInt32(versionLine.Value, out int parsedVersion)) {
				loadedSaveFormatVersion = parsedVersion;
			}
			if (loadedSaveFormatVersion > CurrentSaveFormatVersion) {
				Logger.WriteWarning("Save data format version (" + loadedSaveFormatVersion +
					") is newer than this server understands (" + CurrentSaveFormatVersion +
					"). Loading anyway, but this may be unsafe.");
			}

			PropsLine timeLine = input.TryPopPropsLine("time");
			long value;
			if ((timeLine != null) && (ConvertTools.TryParseInt64(timeLine.Value, out value))) {
				lastMarkServerTime = TimeSpan.FromTicks(value);
			} else {
				Logger.WriteWarning("The Globals section of save is missing the " + LogStr.Ident("Time") + " value or the value is invalid, setting server time to 0");
				lastMarkServerTime = TimeSpan.Zero;
			}
			lastMarkRealTime = MonotonicTime.Now();

			instance.LoadSectionLines(input);
		}


		public static void Load(string filename) {
			ScriptLoader.LoadNewFile(filename);
			Src.WriteLine("Script file loaded.");
		}

		//public static void NetStats() {
		//    GameConn.NetStats();
		//}

		public static string GetMulDocPathFor(string filename) {
			string docPath = Path.Combine(DocsPath, "defaults");
			Tools.EnsureDirectory(docPath, true);

			return Path.Combine(docPath, filename);
		}

		//public static void CompressionStats() {
		//    PacketStats.CompressionStats();
		//}

		//public static void Logout() {
		//    ConsoleDummy conn = Globals.Src as ConsoleDummy;
		//    if (conn!=null) {
		//        if (!conn.IsNativeConsole) {
		//            conn.Close("Commanded to log out.");
		//        } else {
		//            conn.WriteLine("Native console cannot be logged out.");
		//        }
		//    }
		//}

		//public static void ConTest() {
		//	Globals.src.WriteLine(">>>>>> Text Console Test"+Environment.NewLine);
		//	Globals.src.WriteLine(LogStr.Warning("Warning: ")+LogStr.WarningData("this is warning message"+Environment.NewLine));
		//	Globals.src.WriteLine(LogStr.Error("Error: ")+LogStr.ErrorData("this is error message"+Environment.NewLine));
		//	Globals.src.WriteLine(LogStr.Fatal("Fatal: ")+LogStr.FatalData("this is fatal message"+Environment.NewLine));
		//	Globals.src.WriteLine(LogStr.Critical("Critical: ")+LogStr.CriticalData("this is critical message"+Environment.NewLine));
		//	Globals.src.WriteLine("FileLine: "+LogStr.FileLine("Globals.cs",540)+" (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("Highlight: "+LogStr.Highlight("highlighted text")+ " (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("Ident: "+LogStr.Ident("identifiers")+ " (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("FilePos: "+LogStr.FilePos("position in file")+ " (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("File: "+LogStr.File("file and directory names")+ " (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("Number: "+LogStr.Number("numbers")+ " (and this is default style)"+Environment.NewLine);
		//	Globals.src.WriteLine("Global style test..."+Environment.NewLine);
		//	Globals.src.WriteLine(LogStr.SetStyle(LogStyles.Highlight)+LogStr.Number("LogStr.SetStyle(LogStyles.Highlight)")+" called, this text is produced by "+LogStr.Ident("LogStr.Raw()")+" (and highlighted style again)"+Environment.NewLine);
		//	Globals.src.WriteLine("style selected by "+LogStr.Ident("LogStr.SetStyle()")+" is reseted to default style on next line"+Environment.NewLine);
		//	Globals.src.WriteLine("<<<<<< End of Console Test"+Environment.NewLine);
		//}

		public static void RunTests() {
			TestSuite.RunAllTests();
			//PacketSender.DiscardAll();
		}

		//public static string CurrentFile { get {
		//	return WorldSaver.CurrentFile; 
		//} }

		private static long lastMarkRealTime = MonotonicTime.Now(); //#1196 - Stopwatch, not DateTime.Now: clock jumps don't move timers
		private static TimeSpan lastMarkServerTime = TimeSpan.Zero;
		private static int paused;


		public static long TimeInTicks {
			get {
				return TimeAsSpan.Ticks;
			}
		}

		public static double TimeInSeconds {
			get {
				return TimeAsSpan.TotalSeconds;
			}
		}

		public static TimeSpan TimeAsSpan {
			get {
				if (paused > 0) {
					return lastMarkServerTime;
				}
				return lastMarkServerTime + MonotonicTime.Elapsed(lastMarkRealTime, MonotonicTime.Now());
			}
		}

		/// <summary>For sphere compatibility, this returns servertime in tenths of second</summary>
		public long Time {
			get {
				return (long) (TimeAsSpan.TotalSeconds * 10d); //#1196 - was / 10, tens of seconds; nothing live reads it yet (serv.time only in unported quests)
			}
		}

		internal static void PauseServerTime() {
			paused++;
			//Logger.WriteDebug("paused level raised to " + paused);
			//Logger.WriteDebug(new StackTrace());
			if (paused == 1) {
				long current = MonotonicTime.Now();

				lastMarkServerTime = lastMarkServerTime + MonotonicTime.Elapsed(lastMarkRealTime, current);
				lastMarkRealTime = current;

				RunLevelManager.SetPaused();
			}
		}

		internal static void UnPauseServerTime() {
			paused--;
			//Logger.WriteDebug("paused level sank to " + paused);
			//Logger.WriteDebug(new StackTrace());
			Sanity.IfTrueThrow(paused < 0, "Can't UnPause when not paused");
			if (paused == 0) {
				lastMarkRealTime = MonotonicTime.Now();
				RunLevelManager.UnsetPaused();
			}
		}
	}
}