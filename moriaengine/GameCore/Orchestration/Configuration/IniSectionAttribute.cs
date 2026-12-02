using System;

namespace SteamEngine.Orchestration {
	[AttributeUsage(AttributeTargets.Class, Inherited = false)]
	internal sealed class IniSectionAttribute(string name) : Attribute {
		internal string Name { get; } = name;
	}
}
