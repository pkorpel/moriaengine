namespace SteamEngine.CompiledScripts {

	/// <summary>Sphere's locks and keys: a locked door, container or ship part and the key that fits it share a lock uid
	/// (Sphere's MORE1). Whether something is locked is its type (t_door_locked, t_container_locked, ...).</summary>
	public static class Locks {
		private static readonly TagKey lockUidTK = TagKey.Acquire("_lock_uid_");
		private const int KeySearchDepth = 20;

		/// <summary>The lock uid of a lock or of a key. 0 is any key.</summary>
		public static int GetUid(Item item) {
			object uid = item.GetTag(lockUidTK);
			return (uid == null) ? 0 : (int) uid;
		}

		public static void SetUid(Item item, int uid) {
			if (uid == 0) {
				item.RemoveTag(lockUidTK);
			} else {
				item.SetTag(lockUidTK, uid);
			}
		}

		/// <summary>Whether the character may open the lock: for something locked to a house, a rank of friend or above
		/// (Erebor gives them its keys) or a guard owner's pass; otherwise a key with its uid in the backpack or bags in it.</summary>
		public static bool HasKeyFor(Character user, Item locked) {
			House house = locked.LockedTo;
			if (house != null) {
				return (house.RankOf(user) >= HouseRank.Friend) || RentedPlaces.GuardOwnerPasses(user, house);
			}
			return FindKey(user.Backpack, GetUid(locked), KeySearchDepth);
		}

		private static bool FindKey(Container container, int lockUid, int depth) {
			t_key keyType = SingletonScript<t_key>.Instance;
			foreach (Item item in container) {
				if ((item.Type == keyType) && ((lockUid == 0) || (GetUid(item) == lockUid))) {
					return true;
				}
				Container inner = item as Container;
				if ((inner != null) && (depth > 0) && FindKey(inner, lockUid, depth - 1)) {
					return true;
				}
			}
			return false;
		}
	}
}
