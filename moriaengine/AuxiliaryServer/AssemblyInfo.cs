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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.CompilerServices;

// Information about this assembly is defined by the following
// attributes.
//
// change them to the information which is associated with the assembly
// you compile.

[assembly: AssemblyTitle("AuxServer")]
[assembly: AssemblyDescription("SteamEngine Auxiliary Server Executable")]
[assembly: AssemblyConfiguration("")]
[assembly: AssemblyCompany("SteamEngine Team")]
[assembly: AssemblyProduct("SteamEngine")]

// The assembly version has following format :
//
// Major.Minor.Build.Revision
//
// You can specify all values by your own or you can build default build and revision
// numbers with the '*' character (the default):

[assembly: AssemblyVersion("1.0.0.0")]

[assembly: CLSCompliant(true)]

[assembly: ComVisible(false)]
[assembly: InternalsVisibleTo("SteamEngine.Tests")]
[assembly: InternalsVisibleTo("SteamEngine.AuxiliaryServer.Tests")]
