using System.IO;
using Xunit;
using SteamEngine.LScript;
using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests {
	/// <summary>
	/// #763 - which brace lists LScript parses. In LScript "name value" is an assignment
	/// (WhiteSpaceAssigner), so a whitespace-separated random list that starts with an identifier,
	/// like Sphere's "Color = { colors_white 9 color_gray_lt 1 }", collapses into a single element
	/// and the RandomExpression rule fails. The converter writes every list with commas between its
	/// entries (ConvertedTemplateDef.NormalizeBraceLists). FieldValue resolves them as
	/// "return(value)", same as here.
	/// </summary>
	[Collection(EngineCollection.Name)]
	public class RandomExpressionParseTests {
		private static System.Exception CompileFieldValue(string value) {
			var holder = new LScriptHolder();
			return Record.Exception(() => LScriptMain.Compile(holder, new StringReader("return(" + value + ")\n"), 0));
		}

		[Fact]
		public void WhitespaceListStartingWithAnIdentifierDoesNotParse() {
			Assert.NotNull(CompileFieldValue("{ colors_white 9 color_gray_lt 1 }"));
		}

		[Fact]
		public void CommaSeparatedWeightedIdentifierListParses() {
			Assert.Null(CompileFieldValue("{ colors_white, 9, color_gray_lt, 1 }"));
		}

		[Fact]
		public void CommaSeparatedModelListParses() {
			Assert.Null(CompileFieldValue("{ i_chest_metal, 1, i_chest_metal_brass, 1, I_CHEST_WOODEN_BRASS, 1}"));
		}

		[Fact]
		public void NestedWeightedListWithCommasParses() {
			//the converter's one form for Erebor's "{{051a, 051d} 4 {0524, 0526} 3, 0537, 1}" (NormalizeBraceLists)
			Assert.Null(CompileFieldValue("{{051a, 051d}, 4, {0524, 0526}, 3, 0537, 1}"));
		}

		[Fact]
		public void CommaSeparatedNumericRangeStillParses() {
			Assert.Null(CompileFieldValue("{0539, 054a}"));
		}
	}
}
