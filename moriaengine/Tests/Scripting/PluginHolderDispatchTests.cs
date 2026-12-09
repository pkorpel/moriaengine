using System;
using System.Collections.Generic;
using System.Linq;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Scripting {
	/// <summary>Trigger dispatch over a bare <see cref="PluginHolder"/>'s groups and plugins, through all four dispatch methods.</summary>
	[Collection(EngineCollection.Name)]
	public sealed class PluginHolderDispatchTests {
		private static readonly TriggerKey ProbeKey = TriggerKey.Acquire("pluginHolderDispatchProbe");

		public enum Dispatch { Trigger, TryTrigger, CancellableTrigger, TryCancellableTrigger }

		public static TheoryData<Dispatch> AllDispatches =>
			new() { Dispatch.Trigger, Dispatch.TryTrigger, Dispatch.CancellableTrigger, Dispatch.TryCancellableTrigger };

		private readonly ProbePluginDef def = new();
		private readonly List<string> calls = new();

		/// <summary>A plugin deleting itself mid-dispatch still lets the older plugin run.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void APluginRemovingItselfLetsTheOlderOneRun(Dispatch dispatch) {
			var holder = new PluginHolder();
			this.AddPlugin(holder, "back");
			var front = this.AddPlugin(holder, "front");
			front.OnProbe = (plugin, _) => plugin.Delete();

			Fire(holder, dispatch);

			Assert.Equal(new[] { "front", "back" }, this.calls);
			Assert.Null(holder.GetPlugin(Key("front")));
		}

		/// <summary>A plugin removing the next plugin mid-dispatch keeps that plugin from running.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void APluginRemovingTheNextOneSkipsIt(Dispatch dispatch) {
			var holder = new PluginHolder();
			var back = this.AddPlugin(holder, "back");
			this.AddPlugin(holder, "front").OnProbe = (_, cont) => cont.RemovePlugin(back);

			Fire(holder, dispatch);

			Assert.Equal(new[] { "front" }, this.calls);
			Assert.Null(holder.GetPlugin(Key("back")));
		}

		/// <summary>A plugin removing itself and the next plugin still reaches the oldest one.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void APluginRemovingItselfAndTheNextOneReachesTheOldest(Dispatch dispatch) {
			var holder = new PluginHolder();
			this.AddPlugin(holder, "oldest");
			var middle = this.AddPlugin(holder, "middle");
			this.AddPlugin(holder, "newest").OnProbe = (plugin, cont) => {
				plugin.Delete();
				cont.RemovePlugin(middle);
			};

			Fire(holder, dispatch);

			Assert.Equal(new[] { "newest", "oldest" }, this.calls);
			Assert.Null(holder.GetPlugin(Key("newest")));
			Assert.Null(holder.GetPlugin(Key("middle")));
		}

		/// <summary>Plugins removed and added back in reverse order form a list visiting each one once.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void PluginsAddedBackInReverseOrderRunOnce(Dispatch dispatch) {
			var holder = new PluginHolder();
			var older = this.AddPlugin(holder, "older");
			var newer = this.AddPlugin(holder, "newer");
			holder.RemovePlugin(newer);
			holder.RemovePlugin(older);
			holder.AddPlugin(Key("newer"), newer);
			holder.AddPlugin(Key("older"), older);

			// Bound the walk first, so a cyclic list fails here instead of hanging dispatch.
			Assert.Equal(2, holder.GetNonSimplePlugins().Take(3).Count());
			Fire(holder, dispatch);

			Assert.Equal(new[] { "older", "newer" }, this.calls);
		}

		/// <summary>A group removing itself mid-dispatch still lets the older group run.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void AGroupRemovingItselfLetsTheOlderOneRun(Dispatch dispatch) {
			var holder = new PluginHolder();
			this.AddGroup(holder, "back");
			var front = this.AddGroup(holder, "front");
			front.OnProbe = cont => cont.RemoveTriggerGroup(front);

			Fire(holder, dispatch);

			Assert.Equal(new[] { "front", "back" }, this.calls);
		}

		/// <summary>A group removing both groups mid-dispatch keeps the older one from running.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void AGroupRemovingTheOtherSkipsIt(Dispatch dispatch) {
			var holder = new PluginHolder();
			var back = this.AddGroup(holder, "back");
			var front = this.AddGroup(holder, "front");
			front.OnProbe = cont => {
				cont.RemoveTriggerGroup(front);
				cont.RemoveTriggerGroup(back);
			};

			Fire(holder, dispatch);

			Assert.Equal(new[] { "front" }, this.calls);
		}

		/// <summary>Deleting the holder mid-dispatch stops its remaining groups and plugins.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void DeletingTheHolderStopsTheRest(Dispatch dispatch) {
			var holder = new PluginHolder();
			var plugin = this.AddPlugin(holder, "plugin");
			this.AddGroup(holder, "back");
			this.AddGroup(holder, "front").OnProbe = cont => cont.Delete();

			Fire(holder, dispatch);

			Assert.Equal(new[] { "front" }, this.calls);
			Assert.True(plugin.IsDeleted);
		}

		/// <summary>A group or plugin returning 1 cancels the rest in cancellable dispatch only; the others run everything.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void ReturningOneCancelsOnlyCancellableDispatch(Dispatch dispatch) {
			bool cancellable = dispatch is Dispatch.CancellableTrigger or Dispatch.TryCancellableTrigger;
			var expected = cancellable ? TriggerResult.Cancel : TriggerResult.Continue;

			// A cancelling group precedes the other group and every plugin.
			var groups = new PluginHolder();
			this.AddPlugin(groups, "plugin");
			this.AddGroup(groups, "back");
			this.AddGroup(groups, "front").Cancels = true;
			Assert.Equal(expected, Fire(groups, dispatch));
			Assert.Equal(cancellable ? new[] { "front" } : new[] { "front", "back", "plugin" }, this.calls);

			// A cancelling plugin precedes the older plugin.
			this.calls.Clear();
			var plugins = new PluginHolder();
			this.AddPlugin(plugins, "back");
			this.AddPlugin(plugins, "front").Cancels = true;
			Assert.Equal(expected, Fire(plugins, dispatch));
			Assert.Equal(cancellable ? new[] { "front" } : new[] { "front", "back" }, this.calls);
		}

		/// <summary>A plugin's exception propagates from Trigger and CancellableTrigger; the Try variants log it and go on.</summary>
		[Theory]
		[MemberData(nameof(AllDispatches))]
		public void OnlyTryDispatchSwallowsAPluginException(Dispatch dispatch) {
			var holder = new PluginHolder();
			this.AddPlugin(holder, "back");
			this.AddPlugin(holder, "front").Throws = true;

			if (dispatch is Dispatch.TryTrigger or Dispatch.TryCancellableTrigger) {
				Fire(holder, dispatch);
				Assert.Equal(new[] { "front", "back" }, this.calls);
			} else {
				Assert.Throws<ProbeException>(() => Fire(holder, dispatch));
				Assert.Equal(new[] { "front" }, this.calls);
			}
		}

		/// <summary>A plugin another plugin's unassignment moves to a second holder survives the first holder's bulk deletion.</summary>
		[Fact]
		public void BulkDeletionLeavesAPluginMovedToAnotherHolder() {
			var holder = new PluginHolder();
			var other = new PluginHolder();
			var one = this.AddPlugin(holder, "one");
			var two = this.AddPlugin(holder, "two");
			ProbePlugin moved = null;
			one.OnUnAssign = two.OnUnAssign = (gone, _) => {
				// The first plugin unassigned moves the other one away.
				if (moved == null) {
					moved = (gone == one) ? two : one;
					other.AddPlugin(Key("moved"), moved);
				}
			};

			holder.DeletePlugins();

			Assert.Same(moved, other.GetPlugin(Key("moved")));
			Assert.Empty(holder.GetAllPlugins());
			Assert.Equal(1, one.UnAssigned);
			Assert.Equal(1, two.UnAssigned);
		}

		/// <summary>A plugin re-added under another key during bulk deletion is still removed.</summary>
		[Fact]
		public void BulkDeletionRemovesAPluginReaddedUnderAnotherKey() {
			var holder = new PluginHolder();
			var one = this.AddPlugin(holder, "one");
			var two = this.AddPlugin(holder, "two");
			bool readded = false;
			one.OnUnAssign = two.OnUnAssign = (gone, cont) => {
				// The first plugin unassigned moves the other one to a new key on the same holder.
				if (!readded) {
					readded = true;
					var other = (gone == one) ? two : one;
					cont.RemovePlugin(other);
					cont.AddPlugin(Key("readded"), other);
				}
			};

			holder.DeletePlugins();

			Assert.True(readded);
			Assert.Empty(holder.GetAllPlugins());
			Assert.Null(one.Cont);
			Assert.Null(two.Cont);
		}

		/// <summary>A plugin added during bulk deletion is also removed.</summary>
		[Fact]
		public void BulkDeletionRemovesAPluginAddedMeanwhile() {
			var holder = new PluginHolder();
			ProbePlugin added = null;
			this.AddPlugin(holder, "adder").OnUnAssign = (_, cont) => added ??= this.AddPlugin(cont, "added");

			holder.DeletePlugins();

			Assert.NotNull(added);
			Assert.Empty(holder.GetAllPlugins());
			Assert.Null(added.Cont);
		}

		/// <summary>Deleting a plugin directly or by its key marks it deleted and removes it.</summary>
		[Fact]
		public void DeletedPluginsReadAsDeleted() {
			var holder = new PluginHolder();
			var byKey = this.AddPlugin(holder, "byKey");
			var direct = this.AddPlugin(holder, "direct");

			direct.Delete();
			Assert.True(direct.IsDeleted);
			Assert.False(byKey.IsDeleted);
			holder.DeletePlugin(Key("byKey"));

			Assert.True(byKey.IsDeleted);
			Assert.Empty(holder.GetAllPlugins());
		}

		/// <summary>A copied holder gets its own group membership: removing and re-adding one affects only the copy.</summary>
		[Fact]
		public void ACopiedHolderHasItsOwnGroups() {
			var original = new PluginHolder();
			var back = this.AddGroup(original, "back");
			var front = this.AddGroup(original, "front");
			var copy = new PluginHolder(original);
			Assert.True(copy.HasTriggerGroup(front) && copy.HasTriggerGroup(back));

			copy.RemoveTriggerGroup(front);
			Fire(copy, Dispatch.TryTrigger);
			Assert.Equal(new[] { "back" }, this.calls);
			Assert.True(original.HasTriggerGroup(front));

			this.calls.Clear();
			copy.AddTriggerGroup(front);
			Fire(copy, Dispatch.TryTrigger);
			Assert.Equal(new[] { "front", "back" }, this.calls);
		}

		private static PluginKey Key(string name) => PluginKey.Acquire("_pluginHolderDispatch_" + name);

		/// <summary>Adds a recording plugin as the holder's newest, so it runs before those added earlier.</summary>
		private ProbePlugin AddPlugin(PluginHolder holder, string name) {
			var plugin = (ProbePlugin) this.def.Create();
			plugin.Label = name;
			plugin.Calls = this.calls;
			holder.AddPlugin(Key(name), plugin);
			return plugin;
		}

		/// <summary>Adds a recording group as the holder's newest, so it runs before those added earlier.</summary>
		private ProbeGroup AddGroup(PluginHolder holder, string name) {
			var group = new ProbeGroup(name, this.calls);
			holder.AddTriggerGroup(group);
			return group;
		}

		/// <summary>Runs the probe trigger through one dispatch method; the plain variants report Continue.</summary>
		private static TriggerResult Fire(PluginHolder holder, Dispatch dispatch) {
			var args = new ScriptArgs();
			switch (dispatch) {
				case Dispatch.Trigger:
					holder.Trigger(ProbeKey, args);
					return TriggerResult.Continue;
				case Dispatch.TryTrigger:
					holder.TryTrigger(ProbeKey, args);
					return TriggerResult.Continue;
				case Dispatch.CancellableTrigger:
					return holder.CancellableTrigger(ProbeKey, args);
				default:
					return holder.TryCancellableTrigger(ProbeKey, args);
			}
		}

		private sealed class ProbeException : Exception {
		}

		private sealed class ProbeGroup(string name, List<string> calls) : TriggerGroup("e_pluginHolderDispatch_" + name) {
			internal Action<PluginHolder> OnProbe;
			internal bool Cancels;

			/// <summary>Records the probe trigger, runs the configured mutation and returns 1 when cancelling.</summary>
			public override object Run(object self, TriggerKey tk, ScriptArgs sa) {
				if (tk != ProbeKey) {
					return null;
				}
				calls.Add(name);
				this.OnProbe?.Invoke((PluginHolder) self);
				return this.Cancels ? 1 : null;
			}

			public override object TryRun(object self, TriggerKey tk, ScriptArgs sa) => this.Run(self, tk, sa);
		}

		private sealed class ProbePluginDef() : PluginDef("p_pluginHolderDispatch", "PluginHolderDispatchTests", -1) {
			protected override Plugin CreateImpl() => new ProbePlugin();
		}

		private sealed class ProbePlugin : Plugin {
			internal string Label;
			internal List<string> Calls;
			internal Action<ProbePlugin, PluginHolder> OnProbe, OnUnAssign;
			internal bool Cancels, Throws;
			internal int UnAssigned;

			/// <summary>Records the probe trigger and unassignment, runs the configured action, and may cancel or throw.</summary>
			public override object Run(TriggerKey tk, ScriptArgs sa) {
				// Unassignment passes the former holder, which the bulk-deletion cases mutate.
				if (tk == TriggerKey.unAssign) {
					this.UnAssigned++;
					this.OnUnAssign?.Invoke(this, (PluginHolder) sa.Argv[0]);
					return null;
				}
				if (tk != ProbeKey) {
					return null;
				}

				// The holder is read before the action, which may detach this plugin.
				this.Calls.Add(this.Label);
				this.OnProbe?.Invoke(this, this.Cont);
				if (this.Throws) {
					throw new ProbeException();
				}
				return this.Cancels ? 1 : null;
			}
		}
	}
}
