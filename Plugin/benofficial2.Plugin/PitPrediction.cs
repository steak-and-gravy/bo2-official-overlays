using System;
using System.Collections.Generic;

namespace benofficial2.Plugin
{
    internal sealed class TrackTimingProfile
    {
        private readonly double[] _distance;
        private readonly double[] _phase;

        internal TrackTimingProfile(double[] distance, double[] phase)
        {
            _distance = distance;
            _phase = phase;
        }

        internal double TimePhase(double distance) => Interpolate(_distance, _phase, distance);
        internal double Distance(double phase) => Interpolate(_phase, _distance, phase);

        private static double Interpolate(double[] from, double[] to, double value)
        {
            if (value <= 0)
                return 0;
            if (value >= 1)
                return 1;

            int index = Array.BinarySearch(from, value);
            if (index >= 0)
                return to[index];

            int upper = ~index;
            int lower = upper - 1;
            double fraction = (value - from[lower]) / (from[upper] - from[lower]);
            return to[lower] + fraction * (to[upper] - to[lower]);
        }
    }

    internal static class PitPredictionMath
    {
        internal static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
        internal static double Wrap(double value) => value - Math.Floor(value);

        internal static double SignedDistance(double from, double to)
        {
            double delta = Wrap(to - from);
            return delta > 0.5 ? delta - 1 : delta;
        }

        // iRacing lap numbers are one-based. Progress 0.0 is the start of lap 1.
        internal static double NextEntry(double progress, double entry, double leadDistance)
        {
            double candidate = Math.Floor(progress) + entry;
            return candidate < progress + leadDistance ? candidate + 1 : candidate;
        }

        internal static double TimeToMerge(TrackTimingProfile profile, double pace, double progress,
            double entryProgress, double merge, double netLoss)
        {
            double timeToEntry = (Math.Floor(entryProgress) - Math.Floor(progress) +
                profile.TimePhase(Wrap(entryProgress)) - profile.TimePhase(Wrap(progress))) * pace;
            double cleanEntryToMerge = Wrap(profile.TimePhase(merge) -
                profile.TimePhase(Wrap(entryProgress))) * pace;
            return timeToEntry + cleanEntryToMerge + netLoss;
        }
    }

    internal struct PitOpponent
    {
        internal int CarIndex;
        internal int ClassId;
        internal double Progress;
        internal double Pace;
        internal TrackTimingProfile Timing;
        internal bool Fallback;
    }

    internal struct PitNeighbor
    {
        internal int CarIndex;
        internal double Gap;
        internal double Distance;
        internal int LapDifference;
    }

    internal sealed class PitProjection
    {
        internal readonly List<PitNeighbor> Ahead = new List<PitNeighbor>(16);
        internal readonly List<PitNeighbor> Behind = new List<PitNeighbor>(16);
        internal int Overall;
        internal int InClass;
        internal int FallbackCount;

        internal static void Project(PitProjection output, IReadOnlyList<PitOpponent> opponents,
            int playerClass, double merge, double playerMergeProgress, double arrivalSeconds,
            int unknownOverall, int unknownInClass)
        {
            output.Ahead.Clear();
            output.Behind.Clear();
            output.FallbackCount = 0;
            int overall = 1;
            int inClass = 1;
            foreach (var opponent in opponents)
            {
                double timePhase = opponent.Timing.TimePhase(PitPredictionMath.Wrap(opponent.Progress));
                double futurePhase = Math.Floor(opponent.Progress) + timePhase + arrivalSeconds / opponent.Pace;
                double futureDistance = opponent.Timing.Distance(PitPredictionMath.Wrap(futurePhase));
                double futureProgress = Math.Floor(futurePhase) + futureDistance;
                double distance = PitPredictionMath.SignedDistance(merge, futureDistance);
                double mergePhase = opponent.Timing.TimePhase(merge);
                double currentPhase = PitPredictionMath.Wrap(futurePhase);
                double gap = distance >= 0
                    ? PitPredictionMath.Wrap(currentPhase - mergePhase) * opponent.Pace
                    : -PitPredictionMath.Wrap(mergePhase - currentPhase) * opponent.Pace;
                if (Math.Abs(distance) < 1e-8)
                    gap = 0;

                if (futureProgress > playerMergeProgress)
                {
                    overall++;
                    if (opponent.ClassId == playerClass)
                        inClass++;
                }
                if (opponent.Fallback)
                    output.FallbackCount++;

                var row = new PitNeighbor
                {
                    CarIndex = opponent.CarIndex,
                    Gap = gap,
                    Distance = Math.Abs(distance),
                    LapDifference = (int)Math.Round(futureProgress - playerMergeProgress)
                };
                (distance >= 0 ? output.Ahead : output.Behind).Add(row);
            }

            output.Ahead.Sort(CompareDistance);
            output.Behind.Sort(CompareDistance);
            output.Overall = unknownOverall == 0 ? overall : 0;
            output.InClass = unknownInClass == 0 ? inClass : 0;
        }

        private static int CompareDistance(PitNeighbor first, PitNeighbor second)
        {
            int distance = first.Distance.CompareTo(second.Distance);
            return distance != 0 ? distance : first.CarIndex.CompareTo(second.CarIndex);
        }
    }

    internal struct PitFuelWindow
    {
        internal bool Known;
        internal bool StopNeeded;
        internal int MinimumStops;
        internal double Finish;
        internal double LatestEntry;
        internal double EntryDeadline;
        internal double StintLaps;
        internal double FinishStintLaps;
        internal double FinishAllowance;
        internal double ExtraPerStop;
        internal double Fuel;
        internal double Burn;
        internal double Capacity;
        internal double Reserve;
        internal double Progress;

        internal static PitFuelWindow Calculate(double progress, double nextEntry, double finish,
            double fuel, double burn, double capacity, double reserve, double finishAllowance = 0,
            double extraPerStop = 0, double entryToMerge = 0)
        {
            var result = new PitFuelWindow
            {
                Progress = progress,
                Finish = finish,
                EntryDeadline = finish - entryToMerge,
                Fuel = fuel,
                Burn = burn,
                Capacity = capacity,
                Reserve = reserve,
                FinishAllowance = finishAllowance,
                ExtraPerStop = extraPerStop
            };
            if (!PitPredictionMath.IsFinite(progress) || !PitPredictionMath.IsFinite(nextEntry) ||
                !PitPredictionMath.IsFinite(finish) || !PitPredictionMath.IsFinite(fuel) ||
                !PitPredictionMath.IsFinite(burn) || !PitPredictionMath.IsFinite(reserve) ||
                !PitPredictionMath.IsFinite(capacity) || fuel < 0 || burn <= 0 ||
                !PitPredictionMath.IsFinite(finishAllowance) || !PitPredictionMath.IsFinite(extraPerStop) ||
                !PitPredictionMath.IsFinite(entryToMerge) || entryToMerge < 0 || entryToMerge >= 1 ||
                reserve < 0 || finishAllowance < 0 || extraPerStop < 0 || capacity <= reserve || finish <= progress)
                return result;

            double remaining = Math.Max(0, (fuel - reserve) / burn);
            result.StintLaps = Math.Max(0, capacity - reserve - extraPerStop) / burn;
            result.FinishStintLaps = Math.Max(0, capacity - reserve - extraPerStop - finishAllowance) / burn;
            result.Known = true;
            result.StopNeeded = (finish - progress) * burn + reserve + finishAllowance > fuel + 1e-7;
            result.LatestEntry = nextEntry + Math.Floor(Math.Min(progress + remaining, result.EntryDeadline - 1e-6) - nextEntry + 1e-9);
            if (result.LatestEntry >= nextEntry)
                result.MinimumStops = result.StopsFrom(result.LatestEntry);
            return result;
        }

        internal bool CanReach(double entry) => Known && entry < EntryDeadline &&
            (entry - Progress) * Burn + Reserve <= Fuel + 1e-7;

        internal bool IsOpenFor(double entry) => StopNeeded && CanReach(entry) && MinimumStops > 0 &&
            StopsFrom(entry) == MinimumStops;

        internal double FuelToAdd(double entry)
        {
            double target = Math.Min(Capacity, (Finish - entry) * Burn + Reserve + FinishAllowance + ExtraPerStop);
            return Math.Max(0, target - Math.Max(0, Fuel - (entry - Progress) * Burn));
        }

        private int StopsFrom(double entry)
        {
            if (Finish - entry <= FinishStintLaps + 1e-8)
                return 1;

            // Each intermediate tank must reach another occurrence of this pit entry.
            double fullLaps = Math.Floor(StintLaps + 1e-9);
            if (fullLaps < 1)
                return 0;

            double needed = Math.Ceiling((Finish - entry - FinishStintLaps) / fullLaps - 1e-9);
            // The last intermediate stop also has to occur before the finish.
            return entry + needed < EntryDeadline ? 1 + (int)needed : 0;
        }
    }
}
