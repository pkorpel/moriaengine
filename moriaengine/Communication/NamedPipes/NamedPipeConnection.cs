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

using System.IO.Pipes;

namespace SteamEngine.Communication.NamedPipes {
	/// <summary>A named-pipe session backed by the common duplex connection pumps.</summary>
	public sealed class NamedPipeConnection<TState> : AbstractConnection<NamedPipeConnection<TState>, TState, string>
		where TState : class, IConnectionState<NamedPipeConnection<TState>, TState, string> {
		private string pipeName;

		/// <summary>Installs the connected pipe as the session's duplex transport.</summary>
		internal void SetFields(string pipeName, PipeStream pipe) {
			this.pipeName = pipeName;
			this.SetTransport(new StreamTransport(pipe, () => pipe.IsConnected));
		}

		public override string EndPoint => this.pipeName;
		public override bool IsConnected => !this.IsDisposed && this.Transport?.IsConnected == true;
	}
}
