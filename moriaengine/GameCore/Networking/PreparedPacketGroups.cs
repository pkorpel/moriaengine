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

using System.Diagnostics.CodeAnalysis;
using SteamEngine.Orchestration;
using SteamEngine.Common;
using SteamEngine.Communication;
using SteamEngine.Regions;

namespace SteamEngine.Networking {

	public static class PreparedPacketGroups {

		#region LoginDenied
		private static PacketGroup[] loginDeniedPGs = InitLoginDeniedPGs();

		private static PacketGroup[] InitLoginDeniedPGs() {
			PacketGroup[] retVal = new PacketGroup[Tools.GetEnumLength<LoginDeniedReason>()];
			for (int i = 0, n = retVal.Length; i < n; i++) {
				retVal[i] = PacketGroup.Create();
				retVal[i].AcquirePacket<LoginDeniedOutPacket>().Prepare((LoginDeniedReason) i);
			}
			return retVal;
		}

		public static void SendLoginDenied(IConnectionSender conn, LoginDeniedReason why) {
			PacketGroup pg = loginDeniedPGs[(int) why];
			conn.SendPacketGroup(pg);
		}
		/// <summary>Queues a login denial and closes the session.</summary>
		public static void SendLoginDeniedAndClose(IConnectionSender conn, LoginDeniedReason why, string reason) {
			SendLoginDenied(conn, why);
			conn.CloseAfterPendingSends(reason);
		}
		#endregion LoginDenied

		#region TargetCursorCommands
		private static PacketGroup targetGround = InitTargetGround();

		private static PacketGroup InitTargetGround() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<TargetCursorCommandsOutPacket>().Prepare(true);
			return retVal;
		}

		private static PacketGroup targetXYZ = InitTargetXYZ();

		private static PacketGroup InitTargetXYZ() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<TargetCursorCommandsOutPacket>().Prepare(false);
			return retVal;
		}
		private static PacketGroup targetCancelled = InitTargetCancelled();

		private static PacketGroup InitTargetCancelled() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<TargetCursorCommandsOutPacket>().PrepareAsCancel();
			return retVal;
		}

		/// <summary>Sends the cached cursor for ground selection or object-only targeting through the session sender.</summary>
		public static void SendTargettingCursor(IConnectionSender conn, bool ground) {
			// Ground and object-only targeting have distinct prepared protocol flags.
			if (ground) {
				conn.SendPacketGroup(targetGround);
			} else {
				conn.SendPacketGroup(targetXYZ);
			}
		}

		public static void SendCancelTargettingCursor(IConnectionSender conn) {
			conn.SendPacketGroup(targetCancelled);
		}
		#endregion TargetCursorCommands

		#region SetFacet
		private static PacketGroup[] facetChange = InitFacetChange();

		private static PacketGroup[] InitFacetChange() {
			PacketGroup[] retVal = new PacketGroup[Map.FacetCount];
			for (int i = 0, n = retVal.Length; i < n; i++) {
				retVal[i] = PacketGroup.Create();
				retVal[i].AcquirePacket<SetFacetOutPacket>().Prepare(i);
			}
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendFacetChange(IConnectionSender conn, int facet) {
			conn.SendPacketGroup(facetChange[facet]);
		}
		#endregion SetFacet

		#region SetWarMode
		private static PacketGroup[] warMode = InitWarMode();

		private static PacketGroup[] InitWarMode() {
			PacketGroup[] retVal = new PacketGroup[2];
			retVal[0] = PacketGroup.Create();
			retVal[0].AcquirePacket<SetWarModeOutPacket>().Prepare(false);
			retVal[1] = PacketGroup.Create();
			retVal[1].AcquirePacket<SetWarModeOutPacket>().Prepare(true);
			return retVal;
		}

		public static void SendWarMode(IConnectionSender conn, bool enabled) {
			conn.SendPacketGroup(warMode[enabled ? 1 : 0]);
		}
		#endregion SetWarMode

		#region RejectMoveItemRequest
		private static PacketGroup[] pickUpFailed = InitPickupFailed();

		private static PacketGroup[] InitPickupFailed() {
			int n = Tools.GetEnumLength<PickupItemResult>();
			PacketGroup[] retVal = new PacketGroup[n];
			for (int i = 0; i < n; i++) {
				retVal[i] = PacketGroup.Create();
				retVal[i].AcquirePacket<RejectMoveItemRequestOutPacket>().Prepare((PickupItemResult) i);
			}
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendRejectMoveItemRequest(IConnectionSender conn, PickupItemResult msg) {
			conn.SendPacketGroup(pickUpFailed[(int) msg]);
		}
		#endregion RejectMoveItemRequest

		#region RejectDeleteCharacter
		private static PacketGroup[] rejectDeleteCharacter = InitRejectDeleteCharacter();

		private static PacketGroup[] InitRejectDeleteCharacter() {
			PacketGroup[] retVal = new PacketGroup[Tools.GetEnumLength<DeleteCharacterResult>()];
			for (int i = 0, n = retVal.Length; i < n; i++) {
				retVal[i] = PacketGroup.Create();
				retVal[i].AcquirePacket<RejectDeleteCharacterOutPacket>().Prepare((DeleteCharacterResult) i);
			}
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendRejectDeleteCharacter(IConnectionSender conn, DeleteCharacterResult msg) {
			conn.SendPacketGroup(rejectDeleteCharacter[(int) msg]);
		}
		#endregion RejectDeleteCharacter

		#region ResurrectionMenu
		private static PacketGroup deathMessage = InitDeathMessages();
		private static PacketGroup resurrectMessage = InitResurrectMessages();

		private static PacketGroup InitDeathMessages() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<ResurrectionMenuOutPacket>().Prepare(1);
			return retVal;
		}

		private static PacketGroup InitResurrectMessages() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<ResurrectionMenuOutPacket>().Prepare(2);
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendResurrectMessage(IConnectionSender conn) {
			conn.SendPacketGroup(deathMessage);
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendYouAreDeathMessage(IConnectionSender conn) {
			conn.SendPacketGroup(resurrectMessage);
		}
		#endregion ResurrectionMenu

		#region EnableMapDiffFiles
		private static PacketGroup enableMapDiffFiles = InitMapDiff();

		private static PacketGroup InitMapDiff() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<EnableMapDiffFilesOutPacket>().Prepare();
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendEnableMapDiffFiles(IConnectionSender conn) {
			conn.SendPacketGroup(enableMapDiffFiles);
		}
		#endregion EnableMapDiffFiles

		#region ClientVersion
		private static PacketGroup clientVersion = InitClientVersion();

		private static PacketGroup InitClientVersion() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<ClientVersionOutPacket>();
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendClientVersionQuery(IConnectionSender conn) {
			conn.SendPacketGroup(clientVersion);
		}
		#endregion ClientVersion

		#region EnableLockedClientFeatures
		private static PacketGroup clientFeatures = InitClientFeatures();

		private static PacketGroup InitClientFeatures() {
			PacketGroup retVal = PacketGroup.Create();
			retVal.AcquirePacket<EnableLockedClientFeaturesOutPacket>().Prepare(Conf<ClientFeaturesConfiguration>.I.FeaturesFlags);
			return retVal;
		}

		[SuppressMessage("Microsoft.Design", "CA1011:ConsiderPassingBaseTypesAsParameters")]
		public static void SendClientFeatures(IConnectionSender conn) {
			conn.SendPacketGroup(clientFeatures);
		}
		#endregion EnableLockedClientFeatures

		#region OverallLightLevel
		private static PacketGroup[] overallLightLevel = new PacketGroup[0x100];

		/// <summary>Prepares each light-level group on first use and sends its cached payload through the session sender.</summary>
		public static void SendOverallLightLevel(IConnectionSender conn, int lightLevel) {
			PacketGroup pg = overallLightLevel[lightLevel];
			// The game gate serializes first-use creation of this shared wire profile.
			if (pg == null) {
				pg = PacketGroup.Create();
				pg.AcquirePacket<OverallLightLevelOutPacket>().Prepare(lightLevel);
				overallLightLevel[lightLevel] = pg;
			}	
			
			conn.SendPacketGroup(pg);
		}
		#endregion OverallLightLevel

		#region SeasonalInformation
		private static PacketGroup[][] seasonalInformation = InitSeasonalInformation();

		private static PacketGroup[][] InitSeasonalInformation() {
			int seasons = Tools.GetEnumLength<Season>();
			int cursors = Tools.GetEnumLength<CursorType>();
			PacketGroup[][] retVal = new PacketGroup[seasons][];
			for (int s = 0; s < seasons; s++) {
				retVal[s] = new PacketGroup[cursors];
				for (int c = 0; c < cursors; c++) {
					retVal[s][c] = PacketGroup.Create();
					retVal[s][c].AcquirePacket<SeasonalInformationOutPacket>().Prepare((Season) s, (CursorType) c);
				}
			}
			return retVal;
		}

		public static void SendSeasonalInformation(IConnectionSender conn, Season season, CursorType cursor) {
			conn.SendPacketGroup(seasonalInformation[(int) season][(int) cursor]);
		}
		#endregion SeasonalInformation
	}
}