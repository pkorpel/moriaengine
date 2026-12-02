using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	/// <summary>Owns the land flags and item display records read from tiledata.mul.</summary>
	public sealed class TileDataCatalog : ICoreService, IDisposable {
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
			Service<TileDataCatalog>.Register(this);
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
			Service<TileDataCatalog>.Unregister(this);
			disposed = true;
			landFlags = null;
			items = null;
		}

		private void EnsureInitialized() {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (landFlags == null) throw new SEBugException("TileDataCatalog has not been initialized.");
		}

		/// <summary>Reads the fixed land section followed by the item blocks in the classic MUL layout.</summary>
		private (TileFlag[] LandFlags, List<ItemDispidInfo> Items) Load() {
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
			string directory = Path.Combine(settings.DocsPath, "defaults");
			Directory.CreateDirectory(directory);
			return File.CreateText(Path.Combine(directory, "TileData - map tiles.txt"));
		}
	}
}
