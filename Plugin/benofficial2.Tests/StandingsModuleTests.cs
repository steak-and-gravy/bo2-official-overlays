using benofficial2.Plugin;

namespace benofficial2.Tests
{
    [TestClass]
    public sealed class StandingsModuleTests
    {
        [TestMethod]
        public void AssignLeaguePositionsForClass_RanksDriversWithinEachDivision()
        {
            var drivers = new List<Driver>
            {
                new Driver { LivePositionInClass = 1, LeagueDivisionName = "Pro" },
                new Driver { LivePositionInClass = 2, LeagueDivisionName = "Am" },
                new Driver { LivePositionInClass = 3, LeagueDivisionName = "Pro" },
                new Driver { LivePositionInClass = 4, LeagueDivisionName = "Am" },
                new Driver { LivePositionInClass = 5, LeagueDivisionName = string.Empty },
                new Driver { LivePositionInClass = 0, LeagueDivisionName = "Pro" },
            };

            StandingsModule.AssignLeaguePositionsForClass(drivers);

            Assert.AreEqual(1, drivers[0].LeaguePositionInClass);
            Assert.AreEqual(1, drivers[1].LeaguePositionInClass);
            Assert.AreEqual(2, drivers[2].LeaguePositionInClass);
            Assert.AreEqual(2, drivers[3].LeaguePositionInClass);
            Assert.AreEqual(0, drivers[4].LeaguePositionInClass);
            Assert.AreEqual(0, drivers[5].LeaguePositionInClass);
        }

        [TestMethod]
        public void AssignLeaguePositionsForClass_CountsDefaultedDriversInSelectedDivision()
        {
            var resolver = new LeagueDivisionResolver();
            resolver.LoadFromJson(@"{
                ""drivers"": [
                    { ""id"": ""123"", ""name"": ""Known Driver"", ""division"": ""Pro"" }
                ]
            }");

            Assert.IsTrue(resolver.TryResolve("123", "Known Driver", "Am", out LeagueDivisionAccent knownAccent));
            Assert.IsTrue(resolver.TryResolve("999", "Missing Driver", "Am", out LeagueDivisionAccent defaultAccent));

            var drivers = new List<Driver>
            {
                new Driver { LivePositionInClass = 1, LeagueDivisionName = knownAccent.Division },
                new Driver { LivePositionInClass = 2, LeagueDivisionName = defaultAccent.Division },
                new Driver { LivePositionInClass = 3, LeagueDivisionName = "Am" },
            };

            StandingsModule.AssignLeaguePositionsForClass(drivers);

            Assert.AreEqual("Am", defaultAccent.Division);
            Assert.AreEqual(1, drivers[0].LeaguePositionInClass);
            Assert.AreEqual(1, drivers[1].LeaguePositionInClass);
            Assert.AreEqual(2, drivers[2].LeaguePositionInClass);
        }
    }
}
