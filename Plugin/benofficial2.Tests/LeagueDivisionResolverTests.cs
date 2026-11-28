using benofficial2.Plugin;

namespace benofficial2.Tests
{
    [TestClass]
    public sealed class LeagueDivisionResolverTests
    {
        [TestMethod]
        public void TryResolve_PrefersUserIdAndUsesLeagueColor()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""division_colors"": {
                    ""Pro"": ""#112233"",
                    ""ProAm"": ""#EEEEEE""
                },
                ""drivers"": [
                    { ""id"": ""123"", ""name"": ""Wrong Name"", ""division"": ""Pro"" },
                    { ""id"": ""456"", ""name"": ""Jane Driver"", ""division"": ""ProAm"" }
                ]
            }");

            bool resolved = resolver.TryResolve("123", "Jane Driver", out LeagueDivisionAccent accent);

            Assert.IsTrue(resolved);
            Assert.AreEqual("Pro", accent.Division);
            Assert.AreEqual("#112233", accent.Color);
            Assert.AreEqual("#FFFFFF", accent.TextColor);
        }

        [TestMethod]
        public void TryResolve_FallsBackToUserName()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""division_colors"": { ""Am"": ""#F0F0F0"" },
                ""drivers"": [
                    { ""name"": ""Name Only"", ""division"": ""Am"" }
                ]
            }");

            bool resolved = resolver.TryResolve("", "Name Only", out LeagueDivisionAccent accent);

            Assert.IsTrue(resolved);
            Assert.AreEqual("Am", accent.Division);
            Assert.AreEqual("#F0F0F0", accent.Color);
            Assert.AreEqual("#000000", accent.TextColor);
        }

        [TestMethod]
        public void TryResolve_UsesDefaultPaletteWhenLeagueColorIsInvalid()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""division_colors"": { ""Rookie"": ""not-a-color"" },
                ""drivers"": [
                    { ""id"": ""789"", ""name"": ""Rookie Driver"", ""division"": ""Rookie"" }
                ]
            }");

            bool resolved = resolver.TryResolve("789", "Rookie Driver", out LeagueDivisionAccent accent);

            Assert.IsTrue(resolved);
            Assert.AreEqual("Rookie", accent.Division);
            Assert.AreEqual("#C60000", accent.Color);
            Assert.AreEqual("#FFFFFF", accent.TextColor);
        }

        [TestMethod]
        public void TryResolve_ReturnsFalseForUnknownDriver()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""drivers"": [
                    { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Pro"" }
                ]
            }");

            bool resolved = resolver.TryResolve("999", "Unknown Driver", out LeagueDivisionAccent accent);

            Assert.IsFalse(resolved);
            Assert.IsNull(accent);
        }

        [TestMethod]
        public void TryResolve_UsesDefaultDivisionForUnknownDriver()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""division_colors"": { ""ProAm"": ""#445566"" },
                ""drivers"": [
                    { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Pro"" }
                ]
            }");

            bool resolved = resolver.TryResolve("999", "Unknown Driver", "ProAm", out LeagueDivisionAccent accent);

            Assert.IsTrue(resolved);
            Assert.AreEqual("ProAm", accent.Division);
            Assert.AreEqual("#445566", accent.Color);
            Assert.AreEqual("#FFFFFF", accent.TextColor);
        }

        [TestMethod]
        public void TryResolve_DefaultFallbackKeepsCarClassColors()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""division_colors"": { ""Default"": ""#112233"" },
                ""drivers"": [
                    { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Default"" }
                ]
            }");

            Assert.IsTrue(resolver.TryResolve("999", "Unknown Driver", "Default", out LeagueDivisionAccent fallback));
            Assert.AreEqual("Default", fallback.Division);
            Assert.AreEqual(string.Empty, fallback.Color);
            Assert.AreEqual(string.Empty, fallback.TextColor);

            Assert.IsTrue(resolver.TryResolve("123", "Known Driver", "Default", out LeagueDivisionAccent listed));
            Assert.AreEqual("Default", listed.Division);
            Assert.AreEqual("#112233", listed.Color);
            Assert.AreEqual("#FFFFFF", listed.TextColor);
        }

        [TestMethod]
        public void GetReadableTextColor_IgnoresTrailingAlpha()
        {
            Assert.AreEqual("#FFFFFF", LeagueDivisionResolver.GetReadableTextColor("#11223380"));
            Assert.AreEqual("#000000", LeagueDivisionResolver.GetReadableTextColor("#F0F0F080"));
        }

        [TestMethod]
        public void LoadFromFile_ReloadsChangedSource()
        {
            string filePath = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".json");

            try
            {
                File.WriteAllText(filePath, @"{
                    ""division_colors"": { ""Pro"": ""#111111"", ""Am"": ""#EEEEEE"" },
                    ""drivers"": [
                        { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Pro"" }
                    ]
                }");
                File.SetLastWriteTimeUtc(filePath, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc));

                var resolver = new LeagueDivisionResolver();

                Assert.IsTrue(resolver.LoadFromFile(filePath));
                Assert.IsTrue(resolver.TryResolve("123", "Known Driver", out LeagueDivisionAccent firstAccent));
                Assert.AreEqual("Pro", firstAccent.Division);
                Assert.AreEqual("#111111", firstAccent.Color);

                File.WriteAllText(filePath, @"{
                    ""division_colors"": { ""Pro"": ""#111111"", ""Am"": ""#EEEEEE"" },
                    ""drivers"": [
                        { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Am"" }
                    ]
                }");
                File.SetLastWriteTimeUtc(filePath, new DateTime(2026, 1, 1, 0, 0, 2, DateTimeKind.Utc));

                Assert.IsTrue(resolver.LoadFromFile(filePath));
                Assert.IsTrue(resolver.TryResolve("123", "Known Driver", out LeagueDivisionAccent secondAccent));
                Assert.AreEqual("Am", secondAccent.Division);
                Assert.AreEqual("#EEEEEE", secondAccent.Color);
            }
            finally
            {
                if (File.Exists(filePath))
                    File.Delete(filePath);
            }
        }
    }
}
