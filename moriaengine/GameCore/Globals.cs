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

		private static int port;
		public static int Port {
			get { return port; }
		}

		private static string serverName;
		public static string ServerName {
			get { return serverName; }
		}

		public override string Name {
			get {
				return serverName;
			}
			set {
				//serverName = value;
				throw new SEException("Can't set server name directly. It's read from steamengine.ini");
			}
		}

		private static string adminEmail;
		public static string AdminEmail {
			get { return adminEmail; }
		}

		private static string commandPrefix;
		public static string CommandPrefix {
			get { return commandPrefix; }
		}

		private static string alternateCommandPrefix;
		public static string AlternateCommandPrefix {
			get { return alternateCommandPrefix; }
		}

		//Server-wide default only (#104, Part B) - a player's own in-client language
		//choice (GameState's SetLanguageInPacket handling) still overrides this per
		//connection exactly as before; this just picks what a connection starts as
		//before any such packet ever arrives.
		private static Language defaultLanguage;
		public static Language DefaultLanguage {
			get { return defaultLanguage; }
		}

		public static string LogPath => logPath;
		private static string logPath;

		public static bool LogToFiles => Configuration.Files.logToFiles;

		private static string savePath;
		public static string SavePath {
			get { return savePath; }
		}

		private static string mulPath;
		public static string MulPath {
			get { return mulPath; }
		}

		private static readonly string scriptsPath = Path.GetFullPath("./scripts/");
		public static string ScriptsPath {
			get { return scriptsPath; }
		}

		private static string docsPath;
		public static string DocsPath {
			get { return docsPath; }
		}

		private static bool logToConsole;
		public static bool LogToConsole {
			get { return logToConsole; }
			set { logToConsole = value; }
		}

		private static byte maximalPlevel;
		public static byte MaximalPlevel {
			get { return maximalPlevel; }
		}

		private static int plevelOfGM;
		public static int PlevelOfGM {
			get { return plevelOfGM; }
		}

		private static int plevelForLscriptCommands;
		public static int PlevelForLscriptCommands {
			get { return plevelForLscriptCommands; }
		}

		private static bool allowUnencryptedClients;
		public static bool AllowUnencryptedClients {
			get { return allowUnencryptedClients; }
		}

		private static int reachRange;
		public static int ReachRange {
			get { return reachRange; }
		}

		private static int squaredReachRange;
		public static int SquaredReachRange {
			get { return squaredReachRange; }
		}

		private static int defaultAsciiMessageColor;
		public static int DefaultAsciiMessageColor {
			get { return defaultAsciiMessageColor; }
		}

		private static int defaultUnicodeMessageColor;
		public static int DefaultUnicodeMessageColor {
			get { return defaultUnicodeMessageColor; }
		}

		private static bool useMap;
		public static bool UseMap {
			get {
				return useMap;
			}
		}

		private static bool generateMissingDefs;
		public static bool GenerateMissingDefs {
			get { return generateMissingDefs; }
		}

		private static bool useMultiItems;
		public static bool UseMultiItems {
			get { return useMultiItems; }
		}

		private static bool flipDroppedItems;
		public static bool FlipDroppedItems {
			get {
				return flipDroppedItems;
			}
		}

		private static int autosaveMinutes;
		/// <summary>#1173 - minutes between the automatic world saves (scripts/Basic/PeriodicSave.scp), 0 = none.</summary>
		public static int AutosaveMinutes {
			get {
				return autosaveMinutes;
			}
		}

		private static bool readBodyDefs;
		public static bool ReadBodyDefs {
			get { return readBodyDefs; }
		}

		private static bool sendTileDataSpam;
		public static bool SendTileDataSpam {
			get { return sendTileDataSpam; }
		}

		private static bool fastStartUp;
		public static bool FastStartUp {
			get { return fastStartUp; }
		}

		private static bool parallelStartUp;
		public static bool ParallelStartUp {
			get { return parallelStartUp; }
		}

		private static bool netSyncingTracingOn;
		public static bool NetSyncingTracingOn {
			get { return netSyncingTracingOn; }
		}

		private static bool mapTracingOn;
		public static bool MapTracingOn {
			get {
				return mapTracingOn;
			}
		}

		private static bool writeMulDocsFiles;
		public static bool WriteMulDocsFiles {
			get { return writeMulDocsFiles; }
		}


		private static bool resolveEverythingAtStart;
		public static bool ResolveEverythingAtStart {
			get { return resolveEverythingAtStart; }
		}

		private static bool autoAccountCreation;
		public static bool AutoAccountCreation {
			get { return autoAccountCreation; }
			// Settable (not just ini-configured) for the same reason Globals.PaymentSource is -
			// a protocol test needing a second real account (e.g. a 2-player guild/trade
			// scenario) has no other way to get one, since steamengine.ini's default is false
			// and AbstractAccount.HandleLoginAttempt only ever auto-creates the very first
			// account on a fresh server otherwise.
			set { autoAccountCreation = value; }
		}

		private static bool blockOSI3DClient;
		public static bool BlockOSI3DClient {
			get { return blockOSI3DClient; }
		}

		private static int maxConnections;
		public static int MaxConnections {
			get { return maxConnections; }
		}

		private static int speechDistance;
		public static int SpeechDistance {
			get { return speechDistance; }
		}

		private static int emoteDistance;
		public static int EmoteDistance {
			get { return emoteDistance; }
		}

		private static int whisperDistance;
		public static int WhisperDistance {
			get { return whisperDistance; }
		}

		private static int yellDistance;
		public static int YellDistance {
			get { return yellDistance; }
		}

		private static int loginFlags;
		public static int LoginFlags {
			get { return loginFlags; }
		}

		private static int featuresFlags;
		public static int FeaturesFlags {
			get { return featuresFlags; }
		}

		private static int defaultItemModel;
		public static int DefaultItemModel {
			get { return defaultItemModel; }
		}

		private static int defaultCharModel;
		public static int DefaultCharModel {
			get { return defaultCharModel; }
		}

		private static bool hashPasswords;
		public static bool HashPasswords {
			get { return hashPasswords; }
		}

		private static bool scriptFloats;
		public static bool ScriptFloats {
			get { return scriptFloats; }
		}


		private static bool useAosToolTips;
		public static bool UseAosToolTips {
			get { return useAosToolTips; }
		}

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

		private static GlobalsConfiguration configuration;
		/// <summary>The steamengine.ini sections these values come from.</summary>
		internal static GlobalsConfiguration Configuration {
			get { return configuration; }
		}

		/// <summary>
		/// Sets the values Globals serves from the steamengine.ini sections. The orchestrator applies the validated
		/// sections once at startup; until then they come from the file as it is, or the defaults when there is none.
		/// </summary>
		internal static void ApplyConfiguration(GlobalsConfiguration config) {
			configuration = config;

			SetupConfiguration setup = config.Setup;
			serverName = setup.name;
			adminEmail = setup.adminEmail;
			hashPasswords = setup.hashPasswords;
			allowUnencryptedClients = setup.allowUnencryptedClients;

			FilesConfiguration files = config.Files;
			logPath = Path.GetFullPath(files.logPath);
			savePath = Path.GetFullPath(files.savePath);
			docsPath = Path.GetFullPath(files.docsPath);
			useMap = files.useMap;
			generateMissingDefs = files.generateMissingDefs;
			useMultiItems = files.useMultiItems;
			flipDroppedItems = files.flipDroppedItems;
			autosaveMinutes = Math.Max(0, files.autosaveMinutes);
			readBodyDefs = files.readBodyDefs;
			writeMulDocsFiles = files.writeMulDocsFiles;
			mulPath = files.mulPath;

			LoginConfiguration login = config.Login;
			maxConnections = login.maxConnections;
			autoAccountCreation = login.autoAccountCreation;
			blockOSI3DClient = login.blockOSI3DClient;

			port = config.Ports.game;

			TextConfiguration text = config.Text;
			commandPrefix = text.commandPrefix;
			alternateCommandPrefix = text.alternateCommandPrefix;
			defaultLanguage = text.defaultLanguage;
			defaultAsciiMessageColor = text.serverMessageColor;
			defaultUnicodeMessageColor = text.defaultUnicodeMessageColor;

			RangesConfiguration ranges = config.Ranges;
			reachRange = ranges.reachRange;
			squaredReachRange = reachRange * reachRange;
			speechDistance = ranges.speechDistance;
			emoteDistance = ranges.emoteDistance;
			whisperDistance = ranges.whisperDistance;
			yellDistance = ranges.yellDistance;

			PlevelsConfiguration plevels = config.Plevels;
			maximalPlevel = plevels.maximalPlevel;
			plevelOfGM = plevels.plevelOfGM;
			plevelForLscriptCommands = plevels.plevelForLscriptCommands;

			ScriptsConfiguration scripts = config.Scripts;
			resolveEverythingAtStart = scripts.resolveEverythingAtStart;
			defaultItemModel = scripts.defaultItemModel;
			defaultCharModel = scripts.defaultCharModel;
			scriptFloats = scripts.scriptFloats;

			// The client's login and feature flags: LBR always, AOS features with the tooltips (0x8000 enables 0x04-0x20).
			FeaturesConfiguration features = config.Features;
			useAosToolTips = features.useAosToolTips;
			Regions.ActivityGrid.AwakeSeconds = features.npcAreaAwakeSeconds; //#1201
			loginFlags = useAosToolTips ? 0x20 : 0;
			featuresFlags = useAosToolTips ? 0x2 | 0x0008 | 0x8000 : 0x2;

			PerfCounters.Enabled = config.Diagnostics.perfCounters;

			TemporaryConfiguration temporary = config.Temporary;
			fastStartUp = temporary.fastStartUp;
			parallelStartUp = temporary.parallelStartUp;
			sendTileDataSpam = temporary.sendTileDataSpam;
			netSyncingTracingOn = temporary.netSyncingTracingOn;
			mapTracingOn = temporary.mapTracingOn;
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
			return serverName;
		}

		internal static void ClearAll() {
			instance = new Globals();
		}

		internal static void SaveGlobals(SaveStream output) {
			Logger.WriteDebug("Saving globals.");
			output.WriteComment("globals");
			output.WriteLine();
			output.WriteSection("Globals", serverName.Replace(' ', '_'));//the header name is in fact ignored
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
			string docPath = Path.Combine(docsPath, "defaults");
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