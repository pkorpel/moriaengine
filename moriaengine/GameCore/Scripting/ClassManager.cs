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
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using SteamEngine.Common;
using SteamEngine.Orchestration;

namespace SteamEngine.Scripting {

	public delegate void RegisterTGDeleg(TriggerGroup tg);

	public delegate bool SupplyType(Type type);

	public delegate bool SupplyDecoratedType<T>(Type type, T attr) where T : Attribute;

	public delegate void SupplyInstance<T>(T instance);

	public static class ClassManager {
		[SuppressMessage("Microsoft.Naming", "CA1709:IdentifiersShouldBeCasedCorrectly", MessageId = "Member")]
		private static readonly Dictionary<string, Type> allTypesbyName = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);

		private static readonly Dictionary<string, RegisterTGDeleg> registerTGmethods = new Dictionary<string, RegisterTGDeleg>(StringComparer.OrdinalIgnoreCase);

		private static List<SupplyDecoratedTypeBase> supplyDecoratedTypesDelegs = new List<SupplyDecoratedTypeBase>();

		private static List<SupplySubclassInstanceBase> supplySubclassInstanceDelegs = new List<SupplySubclassInstanceBase>();

		private static List<TypeDelegPair> supplySubclassDelegs = new List<TypeDelegPair>();

		public static ICollection<Type> AllManagedTypes {
			get {
				return allTypesbyName.Values;
			}
		} 

		private static Assembly commonAssembly = typeof(LogStr).Assembly;
		public static Assembly CommonAssembly {
			get {
				return commonAssembly;
			}
		}

		private static Assembly coreAssembly = typeof(ClassManager).Assembly;
		public static Assembly CoreAssembly {
			get {
				return coreAssembly;
			}
		}

		public static Assembly ScriptsAssembly {
			get {
				return CompilerInvoker.compiledScripts.assembly;
			}
		}

		//removes all non-core references
		internal static void ForgetScripts() {
			Type[] types = new Type[allTypesbyName.Count];
			allTypesbyName.Values.CopyTo(types, 0);
			allTypesbyName.Clear();
			foreach (Type type in types) {
				if (coreAssembly == type.Assembly) {
					allTypesbyName[type.Name] = type;
				}
			}

			List<SupplyDecoratedTypeBase> tempDecoTypes = new List<SupplyDecoratedTypeBase>(supplyDecoratedTypesDelegs.Count);
			foreach (SupplyDecoratedTypeBase entry in supplyDecoratedTypesDelegs) {
				if (!IsTypeFromScripts(entry.type) && !IsTypeFromScripts(entry.TargetClass)) {
					tempDecoTypes.Add(entry);
				}
			}
			supplyDecoratedTypesDelegs = tempDecoTypes;

			List<SupplySubclassInstanceBase> tempInstances = new List<SupplySubclassInstanceBase>(supplySubclassInstanceDelegs.Count);
			foreach (SupplySubclassInstanceBase entry in supplySubclassInstanceDelegs) {
				if (!IsTypeFromScripts(entry.type) && !IsTypeFromScripts(entry.TargetClass)) {
					tempInstances.Add(entry);
				}
			}
			supplySubclassInstanceDelegs = tempInstances;

			List<TypeDelegPair> tempSubclasses = new List<TypeDelegPair>(supplySubclassDelegs.Count);
			foreach (TypeDelegPair entry in supplySubclassDelegs) {
				if (!IsTypeFromScripts(entry.type)) {
					tempSubclasses.Add(entry);
				}
			}
			supplySubclassDelegs = tempSubclasses;

			//allTypes = new Type[allTypesbyName.Count];
			//allTypesbyName.Values.CopyTo(allTypes, 0);
		}

		private static bool IsTypeFromScripts(Type type) {
			return type.Assembly == ScriptsAssembly;
		}

		public static Type GetType(string name) {
			Type type;
			allTypesbyName.TryGetValue(name, out type);
			return type;
		}

		internal static RegisterTGDeleg GetRegisterTGmethod(string name) {
			RegisterTGDeleg mi;
			registerTGmethods.TryGetValue(name, out mi);
			return mi;
		}

		[SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter")]
		public static void RegisterSupplyDecoratedClasses<T>(SupplyDecoratedType<T> deleg, bool inherited) where T : Attribute {
			supplyDecoratedTypesDelegs.Add(new SupplyDecoratedTypeBaseTuple<T>(deleg, inherited));
		}

		[SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter")]
		public static void RegisterSupplySubclasses<T>(SupplyType deleg) {
			supplySubclassDelegs.Add(new TypeDelegPair(typeof(T), deleg));
		}

		[SuppressMessage("Microsoft.Design", "CA1004:GenericMethodsShouldProvideTypeParameter")]
		public static void RegisterSupplySubclassInstances<T>(SupplyInstance<T> deleg, bool sealedOnly, bool throwIfNoCtor) {
			supplySubclassInstanceDelegs.Add(new SupplySubclassInstanceTuple<T>(deleg, sealedOnly, throwIfNoCtor));
		}

		/// <summary>
		/// Constructs the supplied types through their public parameterless constructors.
		/// Yields each instance before constructing the next; constructor exceptions propagate without reflection wrapping.
		/// </summary>
		/// <exception cref="SEException">A supplied type has no public parameterless constructor.</exception>
		internal static IEnumerable<T> ConstructInstances<T>(IEnumerable<Type> types) {
			// Let the consumer process each instance before another constructor can fail.
			foreach (var type in types) {
				var instance = ConstructInstance(type, BindingFlags.DoNotWrapExceptions)
					?? throw new SEException($"Type '{type.FullName ?? type.Name}' has no public parameterless constructor.");
				yield return (T) instance;
			}
		}

		/// <summary>Invokes a public parameterless constructor, or returns null if the type has none.</summary>
		private static object ConstructInstance(Type type, BindingFlags invokeFlags) =>
			type.GetConstructor(Type.EmptyTypes)?.Invoke(invokeFlags, null, null, null);

		private class TypeDelegPair {
			internal readonly Type type;
			internal readonly SupplyType deleg;

			internal TypeDelegPair(Type type, SupplyType deleg) {
				this.type = type;
				this.deleg = deleg;
			}
		}

		private abstract class SupplySubclassInstanceBase {
			internal readonly bool sealedOnly;
			internal readonly bool throwIfNoCtor;
			internal readonly Type type;

			internal SupplySubclassInstanceBase(bool sealedOnly, bool throwIfNoCtor, Type type) {
				this.sealedOnly = sealedOnly;
				this.throwIfNoCtor = throwIfNoCtor;
				this.type = type;
			}

			internal abstract bool InvokeDeleg(object instance);
			internal abstract Type TargetClass { get; }
		}

		private class SupplySubclassInstanceTuple<T> : SupplySubclassInstanceBase {
			SupplyInstance<T> deleg;

			internal SupplySubclassInstanceTuple(SupplyInstance<T> deleg, bool sealedOnly, bool throwIfNoCtor)
				: base(sealedOnly, throwIfNoCtor, typeof(T)) {
				this.deleg = deleg;
			}

			internal override bool InvokeDeleg(object instance) {
				if (this.deleg != null) {
					this.deleg((T) instance);
					return true;
				}
				return false;
			}

			internal override Type TargetClass {
				get
				{
					if (this.deleg == null) {
						return typeof(void);
					}
					return this.deleg.Method.DeclaringType;
				}
			}
		}

		private abstract class SupplyDecoratedTypeBase {
			internal readonly bool inherited;
			internal readonly Type type;

			internal SupplyDecoratedTypeBase(bool inherited, Type type) {
				this.inherited = inherited;
				this.type = type;
			}

			internal abstract bool InvokeDeleg(Type suppliedType, Attribute attr);
			internal abstract Type TargetClass { get; }
		}

		private class SupplyDecoratedTypeBaseTuple<T> : SupplyDecoratedTypeBase where T : Attribute {
			SupplyDecoratedType<T> deleg;

			internal SupplyDecoratedTypeBaseTuple(SupplyDecoratedType<T> deleg, bool inherited)
				: base(inherited, typeof(T)) {
				this.deleg = deleg;
			}

			internal override bool InvokeDeleg(Type suppliedType, Attribute attr) {
				return this.deleg(suppliedType, (T) attr);
			}

			internal override Type TargetClass {
				get {
					return this.deleg.Method.DeclaringType;
				}
			}
		}

		internal static bool InitClasses(Assembly assembly) {
			Type[] types = assembly.GetTypes();
			if (!InitClasses(types, assembly.GetName().Name)) {
				Logger.WriteCritical("Scripts invalid.");
				return false;
			}
			//allTypes = new Type[allTypesbyName.Count];
			//allTypesbyName.Values.CopyTo(allTypes, 0);
			return true;
		}

		private static bool InitClasses(Type[] types, string assemblyName) {
			bool success = true;

			//first call the Bootstrap methods (if present)
			for (int i = 0; i < types.Length; i++) {
				MethodInfo m = types[i].GetMethod("Bootstrap", BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
				if (m != null) {
					//#1369 - a def made in code as a static field of its def class (`public static XDef instance = new XDef("p_x",
					//"C# scripts", -1).Register()`) has to exist before the world loads, and the original code assumed its
					//initializer had run by the time Bootstrap() was called. .NET 8 runs it only when a field is first read, unless
					//the class has a static constructor of its own, so it's run here.
					try {
						System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(types[i].TypeHandle);
						m.Invoke(null, null);
					} catch (TypeInitializationException e) when (e.InnerException is FatalException) {
						throw e.InnerException;
					} catch (TargetInvocationException e) when (e.InnerException is FatalException) {
						System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(e.InnerException);
						throw;
					} catch (TargetInvocationException e) when (e.InnerException != null) {
						Logger.WriteError(assemblyName, Tools.TypeToString(types[i]), e.InnerException);
						success = false;
					} catch (FatalException) {
						throw;
					} catch (Exception e) {
						Logger.WriteError(assemblyName, Tools.TypeToString(types[i]), e);
						success = false;
					}
				}
			}
			//then Initialize the classes as needed
			for (int i = 0; i < types.Length; i++) {
				try {
					InitClass(types[i]);
				} catch (FatalException) {
					throw;
				} catch (Exception e) {
					Logger.WriteError(assemblyName, Tools.TypeToString(types[i]), e);
					success = false;
				}
			}
			return success;
		}

		private static void InitClass(Type type) {
			allTypesbyName[type.Name] = type;

			foreach (MethodInfo meth in type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly)) {
				if (Attribute.IsDefined(meth, typeof(RegisterWithRunTestsAttribute))) {
					TestSuite.AddTest(meth);
				}
			}

			if (type.IsSubclassOf(typeof(TagHolder))) {
				MethodInfo rtgmi = type.GetMethod("RegisterTriggerGroup",
					BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(TriggerGroup) }, null);
				if (rtgmi != null) {
					RegisterTGDeleg rtgd = (RegisterTGDeleg) Delegate.CreateDelegate(typeof(RegisterTGDeleg), rtgmi);
					registerTGmethods[type.Name] = rtgd;
				}
			}

			//initialise all language classes
			if (type.IsSubclassOf(typeof(CompiledLocStringCollection<>))) {
				MethodInfo locInitMethod = typeof(Loc<>).MakeGenericType(type).GetMethod("Init", BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
				locInitMethod.Invoke(null, null);
			}

			bool match = false;
			foreach (TypeDelegPair entry in supplySubclassDelegs) {
				if (entry.type.IsAssignableFrom(type)) {
					match = match || entry.deleg(type);
				}
			}

			foreach (SupplyDecoratedTypeBase entry in supplyDecoratedTypesDelegs) {
				object[] attribs = type.GetCustomAttributes(entry.type, entry.inherited);
				if (attribs.Length > 0) {
					match = match || entry.InvokeDeleg(type, (Attribute) attribs[0]);
					if (attribs.Length > 1) {
						Logger.WriteWarning("Class " + type + " has more than one " + entry.type + " Attribute defined. What to do...?");
					}
				}
			}

			if (!match) {
				object instance = null;
				foreach (SupplySubclassInstanceBase entry in supplySubclassInstanceDelegs) {
					if (entry.type.IsAssignableFrom(type)) {
						if ((type.IsAbstract) ||
							((entry.sealedOnly) && (!type.IsSealed))) {
							continue;
						}
						// Supply the same instance to all matching callbacks.
						if (instance == null) {
							instance = ConstructInstance(type, BindingFlags.Default);
							if (instance == null && entry.throwIfNoCtor) {
								throw new SEException("No proper constructor.");
							}
						}
						if (instance != null) {
							if (!entry.InvokeDeleg(instance)) {//if there's no loading method, just the constructor, 
								//and if it's an abstractscript, it needs to be registered. Can't be done in AbstractScript constructor itself cos that's too soon.
								//Or it would need some tweaks which I'm not in the mood to do :)
								AbstractScript script = instance as AbstractScript;
								if (script != null) {
									script.Register(); //can't be run inside of the constructor...
								}
							}
						}
					}
				}
			}

			//if (typeof(IImportable).IsAssignableFrom(type)) {
			//    ExportImport.RegisterExportClass(type);
			//}

			//moved to InitClasses method - see above
			/*
			MethodInfo m = type.GetMethod("Bootstrap", BindingFlags.Static|BindingFlags.Public|BindingFlags.DeclaredOnly ); 
			if (m!=null) {
				m.Invoke(null, null);
			}
			*/
		}

		/// <summary>#1163, #1369 - a def made in code must exist before the world loads, or a saved plugin or role naming it is
		/// deleted ("No PluginDef reference loaded ... Deleting.") with its effect. It does when it's a static field of its own def
		/// class, whose initializers InitClasses runs before Bootstrap(), or made in the static constructor of a class with a
		/// Bootstrap() (StatModSpellsUtils). Called after the world loads (reading a field makes its def, so earlier it would hide a
		/// def that wasn't made in time), this reports a def made in code that is held by another class (a plugin class's field is
		/// first read only when the plugin is first made), a plugin def whose class has no Bootstrap() (so nothing ran its
		/// initializer), or one not registered under its name.</summary>
		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		internal static void CheckCodeMadeDefs() {
			foreach (Type type in ScriptsAssembly.GetTypes()) {
				if (type.ContainsGenericParameters ||
						!(typeof(AbstractDef).IsAssignableFrom(type) || typeof(Plugin).IsAssignableFrom(type))) {
					continue;
				}
				List<FieldInfo> defFields = new List<FieldInfo>();
				foreach (FieldInfo field in type.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)) {
					if (!field.IsLiteral && typeof(AbstractDef).IsAssignableFrom(field.FieldType)) {
						defFields.Add(field);
					}
				}
				if (defFields.Count == 0) {
					continue;
				}
				foreach (FieldInfo field in defFields) {
					AbstractDef def;
					try {
						def = field.GetValue(null) as AbstractDef;
					} catch (Exception e) {
						Logger.WriteError("Static initializer of " + Tools.TypeToString(type) + " failed", e);
						break;
					}
					if ((def == null) || (def.HeaderLine >= 0)) {
						continue;
					}
					if (def.GetType() != type) {
						Logger.WriteError(Tools.TypeToString(type) + "." + field.Name + " makes the def '" + def.Defname +
							"', which then exists only once that field is first read: make it a static field of its own class " + Tools.TypeToString(def.GetType()) + ".");
					} else if ((def is PluginDef) && (type.GetMethod("Bootstrap", BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly) == null)) { //a saved plugin names its def
						Logger.WriteError(Tools.TypeToString(type) + "." + field.Name + " makes the def '" + def.Defname +
							"', but " + Tools.TypeToString(type) + " has no Bootstrap(), so it exists only once that field is first read: give the class one.");
					} else if (Service<IScriptCatalog>.I.Find(def.Defname) != def) {
						Logger.WriteError(Tools.TypeToString(type) + "." + field.Name + " holds the def '" + def.Defname +
							"', which isn't registered under that name: a saved plugin or role using it can't load. Register() it.");
					}
				}
			}
		}

		//called by Main on the end of startup/recompile process
		[SuppressMessage("Microsoft.Design", "CA1031:DoNotCatchGeneralExceptionTypes")]
		internal static void InitScripts() {
			Type[] types = commonAssembly.GetTypes();
			if (!InitClasses(types, commonAssembly.GetName().Name)) {
				throw new SEException("Common library invalid.");
			}

			Logger.WriteDebug("Initializing Scripts.");
			foreach (Type type in allTypesbyName.Values) {
				Assembly a = type.Assembly;
				if ((coreAssembly != a) && (commonAssembly != a)) {
					MethodInfo m = type.GetMethod("Init", BindingFlags.Static | BindingFlags.Public | BindingFlags.DeclaredOnly);
					if (m != null) {
						try {
							m.Invoke(null, null);
						} catch (FatalException) {
							throw;
						} catch (Exception e) {
							Logger.WriteError(type.Name, m.Name, e);
						}
					}
				}
			}
			Logger.WriteDebug("Initializing Scripts done.");
		}
	}
}
