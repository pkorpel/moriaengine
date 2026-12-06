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

using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Orchestration;

namespace SteamEngine.Networking {
	/// <summary>Owns connected game clients and broadcasts under the game host gate.</summary>
	internal sealed class GameClientService : IGameClients, ICoreService {
		private readonly HashSet<GameState> clients = new();
		private readonly ReadOnlyCollectionWrapper<GameState> clientsReadOnly;

		/// <summary>Creates the session collection and its read-only view.</summary>
		public GameClientService() {
			this.clientsReadOnly = new ReadOnlyCollectionWrapper<GameState>(this.clients);
		}

		public void Init() { }

		/// <summary>Registers a client and enables world synchronization.</summary>
		public void On_ClientInit(GameState gc) {
			clients.Add(gc);

			SyncQueue.Enable();
		}

		/// <summary>Removes a client and stops synchronization when no sessions remain.</summary>
		public void On_ClientClose(GameState gc) {
			clients.Remove(gc);

			if (clients.Count == 0) {
				// With no viewers the world does not need network synchronization work.
				SyncQueue.Disable();
			}
		}

		public ReadOnlyCollectionWrapper<GameState> AllClients {
			get {
				return clientsReadOnly;
			}
		}

		/// <summary>Enumerates the characters attached to live client sessions.</summary>
		[SuppressMessage("Microsoft.Design", "CA1024:UsePropertiesWhereAppropriate")]
		public IEnumerable<AbstractCharacter> GetAllPlayers() {
			// Connections may exist before character selection and must not yield an absent player.
			foreach (GameState state in clients) {
			    AbstractCharacter ch = state.Character;
			    if (ch != null) {
			        yield return ch;
			    }
			}
		}

		/// <summary>Selects container viewers for items, or visible map viewers for other things.</summary>
		public void SendToClientsWhoCanSee(Thing thing, OutgoingPacket outPacket) {
			// Item containment requires the item-specific visibility path.
			if (thing is AbstractItem item) {
				this.SendToClientsWhoCanSee(item, outPacket);
			} else {
				Broadcast(outPacket, thing.TopObj().GetMap().GetConnectionsWhoCanSee(thing).Select(conn => conn.State.Sender));
			}
		}

		public void SendToClientsWhoCanSee(AbstractCharacter ch, OutgoingPacket outPacket) =>
			Broadcast(outPacket, ch.GetMap().GetConnectionsWhoCanSee(ch).Select(conn => conn.State.Sender));

		/// <summary>Broadcasts an item to open-container viewers or its map viewers.</summary>
		public void SendToClientsWhoCanSee(AbstractItem item, OutgoingPacket outPacket) {
			// Contained items are visible to clients that have the container open.
			if (item.Cont is AbstractItem container) {
				Broadcast(outPacket, OpenedContainers.GetViewers(container)
					.Select(viewer => viewer.GameState?.Sender).Where(sender => sender != null));
			} else {
				Broadcast(outPacket, item.GetMap().GetConnectionsWhoCanSee(item).Select(conn => conn.State.Sender));
			}
		}

		/// <summary>Broadcasts to clients in range of the top-level position.</summary>
		public void SendToClientsInRange(IPoint4D point, int range, OutgoingPacket outPacket) {
			point = point.TopPoint;
			Broadcast(outPacket, point.GetMap().GetConnectionsInRange(point.X, point.Y, range).Select(conn => conn.State.Sender));
		}

		/// <summary>Shares one prepared group across recipients and releases unsent packets when there are no viewers.</summary>
		internal static void Broadcast(OutgoingPacket packet, IEnumerable<IGameSessionSender> recipients) {
			using var group = PacketGroup.AcquireMultiUsePG();
			group.AddPacket(packet);
			// Senders keep immutable payloads, not the group builder or its pooled packet.
			foreach (var sender in recipients) {
				sender.SendPacketGroup(group);
			}
		}

		/// <summary>Records character links before world objects are replaced.</summary>
		public void BackupLinksToCharacters() {
			// Keep only stable identifiers while the world objects are replaced.
			foreach (GameState state in clients) {
				state.BackupLinksToCharacters();
			}
		}

		/// <summary>Restores client references to characters in the loaded world.</summary>
		public void ReLinkCharacters() {
			// Rebind each live session to its replacement world character.
			foreach (GameState state in clients) {
				state.RelinkCharacter();
			}
		}

		/// <summary>Releases saved character-link identifiers after a reload.</summary>
		public void RemoveBackupLinks() {
			// No backup identifiers are needed after all reload consumers have completed.
			foreach (GameState state in clients) {
				state.RemoveBackupLinks();
			}
		}
	}
}