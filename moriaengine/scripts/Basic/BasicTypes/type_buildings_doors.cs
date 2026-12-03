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

namespace SteamEngine.CompiledScripts {

	//a door swings in Door.On_DClick
	public partial class t_door : CompiledTriggerGroup {
	}

	public partial class t_door_open : CompiledTriggerGroup {
	}

	public partial class t_door_locked : CompiledTriggerGroup {
		/// <summary>A locked door on the ground wants its key (Locks.HasKeyFor), whether it stands open or closed, as Sphere's
		/// Use_Item. A GM is told it's locked and passes. Raised after the door's other @denyDClick handlers, so a quest's
		/// handler can let someone through without the key.</summary>
		public TriggerResult On_DenyDClick(Item self, DenyClickArgs args) {
			Character user = args.ClickingChar as Character;
			if ((user == null) || !self.IsOnGround || Locks.HasKeyFor(user, self)) {
				return TriggerResult.Continue;
			}
			if (!user.IsGM) {
				args.Result = new DenyResult_ClilocSysMessage(Door.LockedCliloc);
				return TriggerResult.Cancel;
			}
			user.ClilocSysMessage(Door.LockedCliloc);
			return TriggerResult.Continue;
		}
	}

	public partial class t_portculis : CompiledTriggerGroup {

	}
}
