using System;
using System.IO;
using System.Text;
using Xunit;
using SteamEngine.Tests.Fixtures;

namespace SteamEngine.Tests {
	/// <summary>A constant read while it resolves throws, naming the constant; a value that wants the literal text escapes the
	/// angle brackets, as the converter writes Erebor's "br &lt;br&gt;" (#1587).</summary>
	[Collection(EngineCollection.Name)]
	public class ConstantSelfReferenceTests {
		private static void LoadConstants(string body) {
			using (var stream = new StreamReader(new MemoryStream(Encoding.UTF8.GetBytes("[Constants test_1587]\n" + body + "\n")))) {
				foreach (PropsSection section in PropsFileParser.Load("test_1587.def", stream, _ => true, false)) {
					Constant.Load(section);
				}
			}
		}

		[Fact]
		public void ConstantNamingItselfThrows() {
			LoadConstants("test_1587_self <test_1587_self>");
			Exception e = Record.Exception(() => Constant.GetValue("test_1587_self"));
			Assert.NotNull(e);
			Assert.Contains("test_1587_self", e.ToString());
		}

		[Fact]
		public void EscapedAngleBracketsAreTheText() {
			LoadConstants("test_1587_br \"\\<test_1587_br\\>\"");
			Assert.Equal("<test_1587_br>", Constant.GetValue("test_1587_br"));
		}
	}
}
