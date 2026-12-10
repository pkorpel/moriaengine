using System;
using System.Collections.Generic;
using SteamEngine.CompiledScripts;
using SteamEngine.Tests.Fixtures;
using Xunit;

namespace SteamEngine.Tests.Persistence {
	/// <summary>Deep copies of the collections scripts keep in copyable fields, through the real DeepCopyFactory and the
	/// scripts' collection implementors (GenericListSaver for List&lt;T&gt;, ArraySaver for one-dimensional arrays).</summary>
	[Collection(EngineCollection.Name)]
	public class DeepCopyFactoryTests {
		/// <summary>Registers the collection implementors once per test process; the factory refuses a second registration.</summary>
		public DeepCopyFactoryTests() {
			foreach (IDeepCopyImplementor implementor in new IDeepCopyImplementor[] { new GenericListSaver(), new ArraySaver() }) {
				try {
					DeepCopyFactory.RegisterImplementor(implementor);
				} catch (OverrideNotAllowedException) {
					// Another test in this process registered it already.
				}
			}
		}

		/// <summary>Copies a list into a distinct list containing the same items.</summary>
		[Fact]
		public void AListIsCopiedIntoANewListWithTheSameItems() {
			var original = new List<string> { "a", "b" };

			var copy = (List<string>) DeepCopyFactory.GetCopy(original);

			Assert.NotSame(original, copy);
			Assert.Equal(original, copy);
		}

		/// <summary>Copies arrays into distinct arrays with the same runtime types and elements.</summary>
		[Fact]
		public void ArraysAreCopiedIntoNewArraysOfTheSameType() {
			int[] numbers = { 3, 5 };
			object[] mixed = { "x", 7 };

			var numbersCopy = (int[]) DeepCopyFactory.GetCopy(numbers);
			var mixedCopy = (object[]) DeepCopyFactory.GetCopy(mixed);

			Assert.NotSame(numbers, numbersCopy);
			Assert.Equal(numbers, numbersCopy);
			Assert.NotSame(mixed, mixedCopy);
			Assert.Equal(mixed, mixedCopy);
		}

		/// <summary>A collection inside a collection is copied too, and one referenced twice stays one shared copy.</summary>
		[Fact]
		public void NestedCollectionsAreCopiedAndSharedOnesStayShared() {
			var inner = new List<int> { 1, 2 };
			object[] original = { inner, inner };

			var copy = (object[]) DeepCopyFactory.GetCopy(original);

			var innerCopy = Assert.IsType<List<int>>(copy[0]);
			Assert.NotSame(inner, innerCopy);
			Assert.Equal(inner, innerCopy);
			Assert.Same(innerCopy, copy[1]);
		}
	}
}
