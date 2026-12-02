using System;
using System.Collections.Generic;
using System.IO;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.UoData {
	/// <summary>Owns the read-only multi-model descriptions loaded from multi.idx and multi.mul.</summary>
	public sealed class MultiDataCatalog : ICoreService, IDisposable {
		private readonly MultiDataCatalogConfiguration settings;
		private readonly ILogger log;
		private readonly Dictionary<int, MultiData> multiItems = new();
		private bool initialized;
		private bool disposed;

		internal MultiDataCatalog(MultiDataCatalogConfiguration settings, ILogger log) {
			this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
			this.log = log ?? throw new ArgumentNullException(nameof(log));
		}

		/// <summary>Starts the catalog with the legacy configuration and returns it to the caller that owns shutdown.</summary>
		internal static MultiDataCatalog LegacyInit() {
			var catalog = new MultiDataCatalog(new MultiDataCatalogConfiguration {
				MulPath = Globals.MulPath,
				UseMultiItems = Globals.UseMultiItems,
				WriteMulDocsFiles = Globals.WriteMulDocsFiles,
				DocsPath = Globals.DocsPath
			}, LoggerService.CreateLegacyFacade());
			catalog.Init();
			return catalog;
		}

		/// <summary>Loads the descriptions and optional report, then publishes this instance for transitional callers.</summary>
		public void Init() {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (initialized) throw new SEBugException("MultiDataCatalog has already been initialized.");

			// The instance is not published until every loading step has succeeded.
			multiItems.Clear();
			if (settings.UseMultiItems) {
				Load();
				if (settings.WriteMulDocsFiles) WriteDocs();
			} else {
				log.WriteWarning("Ignoring multi.mul");
			}
			initialized = true;
			Service<MultiDataCatalog>.Register(this);
		}

		/// <summary>Looks up a model in this catalog; a model without multi data returns null.</summary>
		public MultiData GetByModel(int model) {
			ObjectDisposedException.ThrowIf(disposed, this);
			if (!initialized) throw new SEBugException("MultiDataCatalog has not been initialized.");
			multiItems.TryGetValue(model, out var data);
			return data;
		}

		/// <summary>Unpublishes this catalog and releases its descriptions without disposing the injected logger.</summary>
		public void Dispose() {
			Service<MultiDataCatalog>.Unregister(this);
			disposed = true;
			multiItems.Clear();
		}

		/// <summary>Reads each indexed multi model and retains components with positive flags.</summary>
		private void Load() {
			log.WriteLine("Loading " + LogStr.File("Multi.mul") + " - multi items info.");
			string mulFile = Path.Combine(settings.MulPath, "multi.mul");
			string idxFile = Path.Combine(settings.MulPath, "multi.idx");
			if (!File.Exists(mulFile) || !File.Exists(idxFile)) {
				throw new SEException($"Unable to locate '{idxFile}' or '{mulFile}'.");
			}

			int slots = 0, items = 0;
			using (var idx = new BinaryReader(File.OpenRead(idxFile)))
			using (var mul = new BinaryReader(File.OpenRead(mulFile))) {
				// Each 12-byte index record identifies a model slot and its component data.
				for (; idx.BaseStream.Position < idx.BaseStream.Length; slots++) {
					int position = idx.ReadInt32();
					int length = idx.ReadInt32();
					idx.ReadInt32(); // extra
					if (position == -1) continue;

					mul.BaseStream.Seek(position, SeekOrigin.Begin);
					var parts = new List<MultiComponentDescription>(length / 12);
					for (int i = 0; i < length / 12; i++) {
						ushort id = mul.ReadUInt16();
						short offsetX = mul.ReadInt16();
						short offsetY = mul.ReadInt16();
						short offsetZ = mul.ReadInt16();
						int flags = mul.ReadInt32();

						// Zero flags describe placeholders for dynamic items, such as doors.
						if (flags > 0) {
							parts.Add(new MultiComponentDescription(id, offsetX, offsetY, offsetZ, flags));
						}
					}
					multiItems[slots + 0x4000] = new MultiData(parts);
					items++;
				}
			}
			log.WriteDebug("Num of multiItem slots: " + slots);
			log.WriteDebug("Num of multiItems: " + items);
			log.WriteDebug("Finished loading multi.mul");
		}

		/// <summary>Writes the component descriptions for every loaded model.</summary>
		private void WriteDocs() {
			string directory = Path.Combine(settings.DocsPath, "defaults");
			Directory.CreateDirectory(directory);
			using var output = File.CreateText(Path.Combine(directory, "MultiItems.txt"));
			foreach (var entry in multiItems) {
				output.WriteLine("Item: " + entry.Key + "\t Num parts: " + entry.Value.Count);
				for (int i = 0; i < entry.Value.Count; i++) {
					var part = entry.Value[i];
					output.WriteLine("\t ItemId: " + part.ItemId);
					output.WriteLine("\t Offset X: " + part.OffsetX);
					output.WriteLine("\t Offset Y: " + part.OffsetY);
					output.WriteLine("\t Offset Z: " + part.OffsetZ);
					output.WriteLine();
				}
				output.WriteLine();
			}
		}
	}
}
