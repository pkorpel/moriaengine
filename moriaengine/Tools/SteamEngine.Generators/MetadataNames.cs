namespace SteamEngine.Generators;

internal static class MetadataNames {
	internal static class EngineTypes {
		internal const string Thing = "SteamEngine.Thing";
		internal const string AbstractScript = "SteamEngine.AbstractScript";
		internal const string Region = "SteamEngine.Regions.Region";
		internal const string Globals = "SteamEngine.Globals";
		internal const string IAbstractKey = "SteamEngine.IAbstractKey";
		internal const string AbstractAccount = "SteamEngine.AbstractAccount";
		internal const string ViewableClassDataView = "SteamEngine.CompiledScripts.Dialogs.ViewableClassDataView";
		internal const string ScriptHolder = "SteamEngine.Scripting.ScriptHolder";
		internal const string ScriptArgs = "SteamEngine.ScriptArgs";
		internal const string Plugin = "SteamEngine.Plugin";
		internal const string CompiledScriptHolder = "SteamEngine.Scripting.SteamFunctions.CompiledScriptHolder";
		internal const string CompiledTriggerGroup = "SteamEngine.Scripting.TriggerGroups.CompiledTriggerGroup";
		internal const string DeepCopyFactory = "SteamEngine.DeepCopyFactory";
		internal const string IDeepCopyImplementor = "SteamEngine.IDeepCopyImplementor";
		internal const string PropsSection = "SteamEngine.PropsSection";
		internal const string PropsLine = "SteamEngine.PropsLine";
		internal const string SaveStream = "SteamEngine.Persistence.SaveStream";
		internal const string LoadObjectParam = "SteamEngine.Persistence.LoadObjectParam";
		internal const string ObjectSaver = "SteamEngine.Persistence.ObjectSaver";
		internal const string DecoratedClassesSaveImplementor = "SteamEngine.Persistence.DecoratedClassesSaveImplementor";
		internal const string CoreLogger = "SteamEngine.CoreLogger";
		internal const string SEException = "SteamEngine.SEException";
		internal const string FatalException = "SteamEngine.FatalException";
	}

	internal static class AttributeTypes {
		internal const string SaveableData = "SteamEngine.SaveableDataAttribute";
		internal const string CopyableData = "SteamEngine.CopyableDataAttribute";
		internal const string SteamFunction = "SteamEngine.CompiledScripts.SteamFunctionAttribute";
		internal const string ThingTemplate = "SteamEngine.Generators.Abstractions.ThingTemplateAttribute";
		internal const string ThingDefTemplate = "SteamEngine.Generators.Abstractions.ThingDefTemplateAttribute";
		internal const string PluginTemplate = "SteamEngine.Generators.Abstractions.PluginTemplateAttribute";
		internal const string PluginDefTemplate = "SteamEngine.Generators.Abstractions.PluginDefTemplateAttribute";
		internal const string DefField = "SteamEngine.Generators.Abstractions.DefFieldAttribute";
		internal const string DeepCopyableClass = "SteamEngine.DeepCopyableClassAttribute";
		internal const string DeepCopyImplementation = "SteamEngine.DeepCopyImplementationAttribute";
		internal const string SaveableClass = "SteamEngine.Persistence.SaveableClassAttribute";
		internal const string LoadingInitializer = "SteamEngine.Persistence.LoadingInitializerAttribute";
		internal const string LoadingFinalizer = "SteamEngine.Persistence.LoadingFinalizerAttribute";
		internal const string LoadSection = "SteamEngine.Persistence.LoadSectionAttribute";
		internal const string LoadLine = "SteamEngine.Persistence.LoadLineAttribute";
		internal const string Save = "SteamEngine.Persistence.SaveAttribute";
		internal const string ViewableClass = "SteamEngine.CompiledScripts.Dialogs.ViewableClassAttribute";
		internal const string NoShow = "SteamEngine.CompiledScripts.Dialogs.NoShowAttribute";
		internal const string InfoField = "SteamEngine.CompiledScripts.Dialogs.InfoFieldAttribute";
		internal const string Button = "SteamEngine.CompiledScripts.Dialogs.ButtonAttribute";
		internal const string ViewDescriptor = "SteamEngine.CompiledScripts.Dialogs.ViewDescriptorAttribute";
		internal const string GetMethod = "SteamEngine.CompiledScripts.Dialogs.GetMethodAttribute";
		internal const string SetMethod = "SteamEngine.CompiledScripts.Dialogs.SetMethodAttribute";
	}
}
