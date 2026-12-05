using benofficial2.Plugin;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;

namespace benofficial2.Tests
{
    [TestClass]
    public class PitPredictionTests
    {
        private static TrackTimingProfile Linear => new TrackTimingProfile(new[] { 0.0, 1.0 }, new[] { 0.0, 1.0 });

        [TestMethod]
        public void TimingCacheUsesOnTrackSamplesAndRequiresCoverage()
        {
            var cache = new CarEstTimeCache();
            cache.Initialize(1000);
            Assert.IsNull(cache.CreateTimingProfile("gt3"));
            for (int i = 0; i < 20; i++)
            {
                double position = (i + 0.5) / 20;
                double phase = position < 0.5 ? 1.2 * position : 0.6 + 0.8 * (position - 0.5);
                cache.AddEstTime("gt3", position, phase * 100, 100, onTrack: true);
                cache.AddEstTime("gt3", position, 1, 100);
            }
            var timing = cache.CreateTimingProfile("gt3")!;
            Assert.AreEqual(0.30, timing.TimePhase(0.25), 1e-9);
            Assert.AreEqual(0.75, timing.Distance(0.80), 1e-9);
            Assert.AreEqual(0, timing.TimePhase(0), 1e-9);
            Assert.AreEqual(1, timing.TimePhase(1), 1e-9);
            Assert.IsNull(cache.CreateTimingProfile("gt3", 251));
            cache.ClearTimingSamples();
            Assert.IsNull(cache.CreateTimingProfile("gt3"));
            Assert.AreEqual(1, cache.GetEstTime("gt3", 0.25), 1e-9);
        }

        [TestMethod]
        public void MissedPitEntryRollsToTheFollowingLap()
        {
            Assert.AreEqual(13.96, PitPredictionMath.NextEntry(12.961, 0.96, 0), 1e-9);
            Assert.AreEqual(13.96, PitPredictionMath.NextEntry(12.959, 0.96, 0.002), 1e-9);
            Assert.AreEqual(12.96, PitPredictionMath.NextEntry(12.90, 0.96, 0.002), 1e-9);
        }

        [TestMethod]
        public void PitLossIsAddedAfterCleanTravelAcrossStartFinish()
        {
            Assert.AreEqual(51, PitPredictionMath.TimeToMerge(Linear, 100, 10.90, 10.96, 0.06, 35), 1e-9);
        }

        [TestMethod]
        public void MulticlassLappedCarIsPhysicallyAheadButBehindInRaceOrder()
        {
            var projection = new PitProjection();
            var opponents = new[]
            {
                new PitOpponent { CarIndex=1, ClassId=2, Progress=8.97, Pace=100, Timing=Linear },
                new PitOpponent { CarIndex=2, ClassId=1, Progress=10.91, Pace=100, Timing=Linear },
                new PitOpponent { CarIndex=3, ClassId=1, Progress=11.50, Pace=125, Timing=Linear }
            };
            PitProjection.Project(projection, opponents, 1, 0.04, 11.04, 10, 0, 0);
            Assert.AreEqual(1, projection.Ahead[0].CarIndex);
            Assert.AreEqual(3, projection.Ahead[0].Gap, 1e-9);
            Assert.AreEqual(-2, projection.Ahead[0].LapDifference);
            Assert.AreEqual(2, projection.Behind[0].CarIndex);
            Assert.AreEqual(-3, projection.Behind[0].Gap, 1e-9);
            Assert.AreEqual(2, projection.Overall);
            Assert.AreEqual(2, projection.InClass);
        }

        [TestMethod]
        public void EachOpponentUsesItsOwnTimingCurveToCrossTheMerge()
        {
            var profile = new TrackTimingProfile(new[] { 0.0, 0.25, 1.0 }, new[] { 0.0, 0.5, 1.0 });
            var projection = new PitProjection();
            var opponents = new[] { new PitOpponent
                { CarIndex=10, ClassId=1, Progress=9.20, Pace=100, Timing=profile } };
            PitProjection.Project(projection, opponents, 1, 0.25, 10.25, 15, 1, 0);
            Assert.AreEqual(5, projection.Ahead[0].Gap, 1e-9);
            Assert.AreEqual(0, projection.Overall);
            Assert.AreEqual(1, projection.InClass);
        }

        [TestMethod]
        public void ExactlyAlongsideIsARealZeroAndRemainsVisible()
        {
            var projection = new PitProjection();
            PitProjection.Project(projection, new[] { new PitOpponent
                { CarIndex=10, ClassId=1, Progress=2.25, Pace=100, Timing=Linear } }, 1, 0.25, 3.25, 0, 0, 0);
            Assert.AreEqual(1, projection.Ahead.Count);
            Assert.AreEqual(0, projection.Ahead[0].Gap, 1e-9);
        }

        [TestMethod]
        public void FuelWindowUsesReserveAtActualEntryNotTheTimingLine()
        {
            var plan = PitFuelWindow.Calculate(4.82, 4.92, 8, 1.4, 3, 20, 1);
            Assert.IsTrue(plan.CanReach(4.92));
            Assert.IsTrue(plan.IsOpenFor(4.92));
            Assert.IsFalse(plan.CanReach(5.92));
            Assert.AreEqual(9.14, plan.FuelToAdd(4.92), 1e-9);
            Assert.IsFalse(PitFuelWindow.Calculate(4.82, 4.92, 8, 1.2, 3, 20, 1).IsOpenFor(4.92));
        }

        [TestMethod]
        public void EarlyExtraStopDoesNotOpenTheFuelWindow()
        {
            var plan = PitFuelWindow.Calculate(0, 0.9, 12, 8, 2, 12, 1);
            Assert.AreEqual(2, plan.MinimumStops);
            Assert.IsTrue(plan.CanReach(0.9));
            Assert.IsFalse(plan.IsOpenFor(0.9));
            Assert.IsTrue(plan.IsOpenFor(1.9));
        }

        [TestMethod]
        public void FinishBufferDoesNotConsumeTheReserveNeededToReachPitEntry()
        {
            var plan = PitFuelWindow.Calculate(4.82, 4.92, 8, 1.4, 3, 20, 1, finishAllowance: 2, extraPerStop: 0.3);
            Assert.IsTrue(plan.IsOpenFor(4.92));
            Assert.AreEqual(11.44, plan.FuelToAdd(4.92), 1e-9);
        }

        [TestMethod]
        public void StopThatRejoinsAfterTheFinishCannotExtendTheFuelWindow()
        {
            var plan = PitFuelWindow.Calculate(5.7, 5.96, 8, 6.4, 2.5, 20, 0.5, finishAllowance: 1, entryToMerge: 0.1);
            Assert.AreEqual(6.96, plan.LatestEntry, 1e-9);
            Assert.IsFalse(plan.CanReach(7.96));
        }

        [TestMethod]
        public void FuelToFinishLeavesWindowClosed()
        {
            var plan = PitFuelWindow.Calculate(5.2, 5.95, 8, 16, 3, 20, 1);
            Assert.IsTrue(plan.Known);
            Assert.IsFalse(plan.StopNeeded);
            Assert.IsFalse(plan.IsOpenFor(5.95));
        }

        [TestMethod]
        public void LearnsOnlyACompleteServicedStopAcrossStartFinish()
        {
            var tracker = new PitLossTracker();
            Assert.IsTrue(ObserveStop(tracker, serviced: true, clearDuringStop: false, out double loss));
            Assert.AreEqual(16, loss, 1);
            Assert.IsFalse(ObserveStop(new PitLossTracker(), serviced: false, clearDuringStop: false, out _));
            Assert.IsFalse(ObserveStop(new PitLossTracker(), serviced: true, clearDuringStop: true, out _));
        }

        private static bool ObserveStop(PitLossTracker tracker, bool serviced, bool clearDuringStop, out double loss)
        {
            tracker.Observe(1, 0, 0.95, false, false, 0.96, 0.1, 0.1, 100, Linear, out _);
            for (int time = 1; time < 31; time++)
            {
                tracker.Observe(1, time, (0.96 + 0.14 * (time - 1) / 30) % 1, true,
                    serviced && time >= 8 && time <= 20, 0.96, 0.1, 0.1, 100, Linear, out _);
                if (clearDuringStop && time == 12)
                    tracker.Clear();
            }
            return tracker.Observe(1, 31, 0.1, false, false, 0.96, 0.1, 0.1, 100, Linear, out loss);
        }

        [TestMethod]
        public void FieldLossWaitsForUsableSampleCountAndUsesMedian()
        {
            var samples = new PitLossSamples();
            Assert.IsNull(samples.Add(29, 3));
            Assert.IsNull(samples.Add(60, 3));
            var estimate = samples.Add(30, 3)!;
            Assert.AreEqual(30, estimate.Seconds, 1e-9);
            Assert.AreEqual(3, estimate.Samples);
            Assert.AreEqual(30, estimate.Spread, 1e-9);
        }

        [TestMethod]
        public void MapInterpolatesTheExistingLayoutGeometryAndRejectsMissingData()
        {
            var geometry = new JArray();
            for (int i = 0; i <= 40; i++)
            {
                double p = i / 40.0;
                geometry.Add(new JObject { ["p"] = p, ["Value"] = new JArray(100 * p, 19, 10) });
            }
            var point = PitMapGeometry.Interpolate(geometry, 0.33);
            Assert.IsTrue(point.HasValue);
            Assert.AreEqual(0.33, point.GetValueOrDefault().X, 1e-9);
            Assert.AreEqual(0.5, point.GetValueOrDefault().Y, 1e-9);
            Assert.IsFalse(PitMapGeometry.Interpolate(new JArray(), 0.33).HasValue);
        }
    }
}
