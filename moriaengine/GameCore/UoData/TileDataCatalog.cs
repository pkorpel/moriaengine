using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	public interface ITileDataCatalog {
		int ItemCount { get; }
		TileFlag GetTileFlags(int id);
		ItemDispidInfo GetItemInfo(int model);
		void GenerateMissingDefs();
	}

	/// <summary>Owns the land flags and item display records read from tiledata.mul.</summary>
	public sealed class TileDataCatalog : ITileDataCatalog, ICoreService, IDisposable {
		private const string TileDataFileName = "tiledata.mul";
		private const int TilesPerBlock = 32;
		private const int BlockHeaderLength = 4;
		private const int LandBlockLength = BlockHeaderLength + TilesPerBlock * 26;
		private const int ItemBlockLength = BlockHeaderLength + TilesPerBlock * 37;
		private const int LandSectionLength = (TileData.numLandTiles / TilesPerBlock) * LandBlockLength;

		private readonly UoDataConfiguration settings;
		private readonly ILogger log;
		private TileFlag[] landFlags;
		private List<ItemDispidInfo> items;
		private bool disposed;

		internal TileDataCatalog(UoDataConfiguration settings, ILogger log) {
			this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
			this.log = log ?? throw new ArgumentNullException(nameof(log));
		}

		/// <summary>Starts the catalog with the supplied settings and returns it to the caller that owns shutdown.</summary>
		public static TileDataCatalog LegacyInit(UoDataConfiguration settings) {
			var catalog = new TileDataCatalog(settings, LoggerService.CreateLegacyFacade());
			catalog.Init();
			return catalog;
		}

		/// <summary>Reads both tile tables before publishing the catalog for transitional callers.</summary>
		public void Init() {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (landFlags != null) throw new SEBugException("TileDataCatalog has already been initialized.");

			(landFlags, items) = Load();
			Service<ITileDataCatalog>.Register(this);
		}

		public int ItemCount {
			get {
				EnsureInitialized();
				return items.Count;
			}
		}

		public TileFlag GetTileFlags(int id) {
			EnsureInitialized();
			return landFlags[id];
		}

		/// <summary>Looks up an item display record, returning null if the model is outside the item table.</summary>
		public ItemDispidInfo GetItemInfo(int model) {
			EnsureInitialized();
			return model >= 0 && model < items.Count ? items[model] : null;
		}

		/// <summary>Unpublishes the catalog and releases its tiles without disposing the injected logger.</summary>
		public void Dispose() {
			Service<ITileDataCatalog>.Unregister(this);
			disposed = true;
			landFlags = null;
			items = null;
		}

		/// <summary>Writes optional stub item defs for catalog entries without a loaded script def.</summary>
		public void GenerateMissingDefs() {
			EnsureInitialized();
			if (settings.GenerateMissingDefs) {
				string itemdefsPath = Tools.CombineMultiplePaths(Globals.ScriptsPath, "defaults", "itemdefs");
				Tools.EnsureDirectory(itemdefsPath, true);

				StreamWriter scr = File.AppendText(Path.Combine(itemdefsPath, "newItemDefsFromMuls.def"));
				StreamWriter nonexistant = null;
				string filepath = null;
				if (settings.WriteMulDocsFiles) {
					filepath = GetMulDocPathFor("Free (unused) itemID numbers.txt");
					nonexistant = File.CreateText(filepath);
				}
				int numWritten = 0;
				int numNonexistant = 0;
				int lastItemNum = 0;
				ItemDispidInfo lastItem = null;
				for (int a = 0; a < items.Count; a++) {
					AbstractItemDef def = ThingDef.FindItemDef(a);
					if (def == null) {
						ItemDispidInfo idi = items[a];
						if (idi.IsEmpty) {
							numNonexistant++;
							if (settings.WriteMulDocsFiles) {
								nonexistant.WriteLine("0x" + a.ToString("x", CultureInfo.InvariantCulture));
							}
						} else {
							if (numWritten == 0) {
								scr.WriteLine("\n\n\n//-------------- Written " + DateTime.Now + " --------------//\n");
							}
							numWritten++;
							if (lastItem == null || !lastItem.Equals(idi)) {
								lastItem = idi;
								lastItemNum = a;
								string name = "Unnamed";
								if (idi.SingularName.Length > 0) {
									name = idi.SingularName;
								}
								//defname, category, subsection, description
								scr.WriteLine("");
								string type = "ItemDef";
								if (TileData.HasFlag(idi.Flags, TileFlag.Wearable)) {
									type = "EquippableDef";
								}
								if (TileData.HasFlag(idi.Flags, TileFlag.Container)) {
									type = "ContainerDef";
								}
								scr.WriteLine("[" + type + " 0x" + a.ToString("x", CultureInfo.InvariantCulture) + "]");
								scr.WriteLine("Model=0x" + a.ToString("x", CultureInfo.InvariantCulture));
								scr.WriteLine("Name=\"" + name + "\"");
								if (TileData.HasFlag(idi.Flags, TileFlag.Wearable)) {
									scr.WriteLine("Layer=" + idi.Quality);
								} else {
									scr.WriteLine("//Quality=" + idi.Quality);
								}
								if (TileData.HasFlag(idi.Flags, TileFlag.Container)) {
									scr.WriteLine("//MaxContents=" + idi.Height);
								} else {
									scr.WriteLine("//Height=" + idi.Height);
								}
								scr.WriteLine("//Weight=" + idi.Weight);
								scr.WriteLine("//Unknown=" + idi.Unknown1);
								scr.WriteLine("//Min Items to display this art=" + idi.MinItemsToDisplayThisArt);
								scr.WriteLine("//AnimID=0x" + idi.AnimId.ToString("x", CultureInfo.InvariantCulture));
								scr.WriteLine("//Quantity (Wpn/armor type)=" + idi.Quantity);
								scr.WriteLine("//Unknown2=" + idi.Unknown2);
								scr.WriteLine("//Hue=" + idi.Hue);
								scr.WriteLine("//Unknown3=" + idi.Unknown3);
								//if (idi.weight==255) {
								//    scr.WriteLine("Flag=attr_move_never");
								//}
								//if (TileData.HasFlag(idi.flags,TileFlag.noshoot)) {
								//    scr.WriteLine("Flag=attr_block");
								//}
								//if (TileData.HasFlag(idi.flags,TileFlag.window) || (TileData.HasFlag(idi.flags,TileFlag.impassable) && !TileData.HasFlag(idi.flags,TileFlag.noshoot))) {
								//    scr.WriteLine("Flag=attr_cover");
								//}
								if (TileData.HasFlag(idi.Flags, TileFlag.Stackable)) {
									scr.WriteLine("Stackable=1");
								}
								scr.WriteLine("//Tiledata flags = " + idi.Flags);
							} else {
								string type = "ItemDef";
								if (TileData.HasFlag(idi.Flags, TileFlag.Wearable)) {
									type = "EquippableDef";
								}
								if (TileData.HasFlag(idi.Flags, TileFlag.Container)) {
									type = "ContainerDef";
								}
								scr.WriteLine("[" + type + " 0x" + a.ToString("x", CultureInfo.InvariantCulture) + "]");
								scr.WriteLine("Model=0x" + a.ToString("x", CultureInfo.InvariantCulture));
								scr.WriteLine("DupeItem=0x" + lastItemNum.ToString("x", CultureInfo.InvariantCulture));
							}

						}
					}
				}
				scr.Close();
				if (settings.WriteMulDocsFiles) {
					nonexistant.Close();
				}
				if (numWritten > 0) {
					Console.WriteLine("Wrote " + numWritten + " basic itemdefs (for which there were no itemdefs in the scripts), to " + itemdefsPath + "/fromTileData.def.");
				}
				if (settings.WriteMulDocsFiles && (numNonexistant > 0)) {
					Console.WriteLine("Tiledata.mul appears to contain " + numNonexistant + " free slots. These have been recorded in " + filepath + ".");
				}
				if (settings.WriteMulDocsFiles) {
					DumpInfoFromTileData();
				}
			}
		}

		/// <summary>Writes item display metadata and flag groupings from this catalog.</summary>
		private void DumpInfoFromTileData() {
			string tiledataDocPath = GetMulDocPathFor("tiledata");
			Tools.EnsureDirectory(tiledataDocPath, true);

			StreamWriter scr = new StreamWriter(Path.Combine(tiledataDocPath, "item dispids.txt"));

			StreamWriter[] sw = new StreamWriter[32];
			for (int flagNum = 0; flagNum < 32; flagNum++) {
				string flagName = Enum.GetName(typeof(TileFlag), flagNum);
				sw[flagNum] = File.CreateText(Path.Combine(tiledataDocPath, flagName + ".txt"));
				sw[flagNum].WriteLine("//This lists all items with the " + flagName + " flag (0x" + TileData.GetFlagFromFlagNum(flagNum).ToString("x") + ")");
			}
			scr.WriteLine("//This is not a script.");
			for (int a = 0; a < items.Count; a++) {
				ItemDispidInfo idi = items[a];
				scr.WriteLine("");
				scr.WriteLine("[Dispid 0x" + a.ToString("x", CultureInfo.InvariantCulture) + "]");
				string name = "Unnamed";
				if (idi.SingularName.Length > 0) {
					name = idi.SingularName;
				}
				scr.WriteLine("Name=" + name);
				if (TileData.HasFlag(idi.Flags, TileFlag.Wearable)) {
					scr.WriteLine("Layer=" + idi.Quality);
				} else {
					scr.WriteLine("Quality=" + idi.Quality);
				}
				if (TileData.HasFlag(idi.Flags, TileFlag.Container)) {
					scr.WriteLine("Height, or Size (Determines the max # of items that can be held in it?)=" + idi.Height);
				} else {
					scr.WriteLine("Height=" + idi.Height);
				}
				scr.WriteLine("Weight=" + idi.Weight);
				if (idi.Weight == 255) {
					scr.WriteLine("\t(Too heavy to move)");
				}
				scr.WriteLine("Unknown=" + idi.Unknown1);
				scr.WriteLine("Min Items to display this art (Probably used by the client with stackables)=" + idi.MinItemsToDisplayThisArt);
				scr.WriteLine("AnimID=0x" + idi.AnimId.ToString("x", CultureInfo.InvariantCulture));
				scr.WriteLine("Quantity (Wpn/armor type)=" + idi.Quantity);
				scr.WriteLine("Unknown2=" + idi.Unknown2);
				scr.WriteLine("Hue=" + idi.Hue);
				scr.WriteLine("Unknown3=" + idi.Unknown3);
				scr.WriteLine("Tiledata flags = " + idi.Flags);

				for (int flagNum = 0; flagNum < 32; flagNum++) {
					if (TileData.HasFlagNum(idi.Flags, flagNum)) {
						sw[flagNum].WriteLine("0x" + a.ToString("x", CultureInfo.InvariantCulture) + ") " + name);

					}
				}


			}
			for (int flagNum = 0; flagNum < 32; flagNum++) {
				sw[flagNum].Close();
			}
			scr.Close();
		}

		private string GetMulDocPathFor(string filename) {
			string directory = Path.Combine(settings.ResolvedDocsPath, "defaults");
			Tools.EnsureDirectory(directory, true);
			return Path.Combine(directory, filename);
		}

		private void EnsureInitialized() {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (landFlags == null) throw new SEBugException("TileDataCatalog has not been initialized.");
		}

		/// <summary>Reads the fixed land section followed by the item blocks in the classic MUL layout.</summary>
		private (TileFlag[] LandFlags, List<ItemDispidInfo> Items) Load() {
			Tools.EnsureDirectory(settings.MulPath, true);
			string path = Path.Combine(settings.MulPath, TileDataFileName);
			log.WriteDebug("Loading " + LogStr.File(TileDataFileName) + " - terrain tile info.");
			using var reader = new BinaryReader(File.OpenRead(path));
			long itemLength = reader.BaseStream.Length - LandSectionLength;
			if (itemLength < 0 || itemLength % ItemBlockLength != 0) {
				throw new EndOfStreamException($"'{path}' does not contain a complete land section and full item blocks.");
			}

			var flags = LoadLand(reader);
			log.WriteDebug("Loading " + LogStr.File(TileDataFileName) + " - item dispid info.");
			int itemBlocks = checked((int) (itemLength / ItemBlockLength));
			var records = new List<ItemDispidInfo>(checked(itemBlocks * TilesPerBlock));
			long bytes = 0;
			for (int block = 0; block < itemBlocks; block++) {
				reader.ReadUInt32(); // block header
				for (int tile = 0; tile < TilesPerBlock; tile++) {
					var tileFlags = (TileFlag) reader.ReadUInt32();
					byte weight = reader.ReadByte();
					byte quality = reader.ReadByte();
					ushort unknown = reader.ReadUInt16();
					byte minItemsToDisplayThisArt = reader.ReadByte();
					byte quantity = reader.ReadByte();
					ushort animId = reader.ReadUInt16();
					byte unknown2 = reader.ReadByte();
					byte hue = reader.ReadByte();
					ushort unknown3 = reader.ReadUInt16();
					byte height = reader.ReadByte();
					string name = Utility.GetCAsciiString(reader, 20);
					bytes += 20 + name.Length * 2;
					records.Add(new ItemDispidInfo(records.Count, tileFlags, weight, quality, unknown,
						minItemsToDisplayThisArt, quantity, animId, unknown2, hue, unknown3, height, name));
				}
			}
			log.WriteLine("Finished loading tiledata.mul, item dispid info takes about " + LogStr.Number(bytes) +
				" bytes or " + LogStr.Number(bytes / 1024) + " KB or " + LogStr.Number(bytes / (1024 * 1024)) + " MB (of RAM).");
			return (flags, records);
		}

		/// <summary>Reads the terrain flags and optionally writes the land tile report.</summary>
		private TileFlag[] LoadLand(BinaryReader reader) {
			using var report = settings.WriteMulDocsFiles ? CreateLandReport() : null;
			var flags = new TileFlag[TileData.numLandTiles];
			for (int tileId = 0; tileId < flags.Length;) {
				reader.ReadUInt32(); // block header
				for (int tile = 0; tile < TilesPerBlock; tile++, tileId++) {
					flags[tileId] = (TileFlag) reader.ReadUInt32();
					ushort textureId = reader.ReadUInt16();
					string name = Utility.GetCAsciiString(reader, 20);
					if (report != null && (name.Length > 0 || textureId != 0)) {
						report.WriteLine("TileID: 0x" + tileId.ToString("x", CultureInfo.InvariantCulture) + " (" +
							tileId + ")\tName: " + name + "\tFlags: " + flags[tileId] + "\ttexId: " + textureId);
					}
				}
			}
			return flags;
		}

		private StreamWriter CreateLandReport() {
			string directory = Path.Combine(settings.ResolvedDocsPath, "defaults");
			Directory.CreateDirectory(directory);
			return File.CreateText(Path.Combine(directory, "TileData - map tiles.txt"));
		}
	}
}
