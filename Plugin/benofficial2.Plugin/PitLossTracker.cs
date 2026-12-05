using System;
using System.Collections.Generic;

namespace benofficial2.Plugin
{
    internal sealed class PitLossTracker
    {
        private sealed class Visit
        {
            internal bool InLane;
            internal double Entry;
            internal double StallSince = double.NaN;
            internal bool Serviced;
            internal bool WaitingForMerge;
            internal double PitExitTime;
            internal bool ObservedEntry;
            internal double LastDistance;
            internal double LastTime;
        }

        private readonly Dictionary<int, Visit> _visits = new Dictionary<int, Visit>();
        private const double BoundaryTolerance = 0.015;

        internal void Clear() => _visits.Clear();
        internal void Remove(int carIndex) => _visits.Remove(carIndex);

        internal bool Observe(int carIndex, double time, double position, bool inLane, bool inStall,
            double entry, double pitExit, double merge, double pace, TrackTimingProfile timing,
            out double loss)
        {
            loss = 0;
            if (!_visits.TryGetValue(carIndex, out var visit))
            {
                // Arriving mid-stop establishes state, but leaves ObservedEntry
                // false so this visit cannot produce a partial loss sample.
                _visits[carIndex] = new Visit { InLane = inLane, LastDistance = position, LastTime = time };
                return false;
            }
            if (time <= visit.LastTime || time - visit.LastTime > 1.0)
            {
                if (time != visit.LastTime)
                    _visits.Remove(carIndex);
                return false;
            }

            double previousPosition = visit.LastDistance;
            double previousTime = visit.LastTime;
            visit.LastDistance = position;
            visit.LastTime = time;
            double travel = PitPredictionMath.SignedDistance(previousPosition, position);
            if (Math.Abs(travel) > 0.08)
            {
                _visits.Remove(carIndex);
                return false;
            }

            if (inLane)
            {
                if (!visit.InLane)
                {
                    visit.InLane = true;
                    visit.Entry = CrossingTime(previousTime, previousPosition, time, position, entry);
                    visit.ObservedEntry = Math.Abs(PitPredictionMath.SignedDistance(entry, position)) <= BoundaryTolerance &&
                        Math.Abs(PitPredictionMath.SignedDistance(entry, previousPosition)) <= BoundaryTolerance;
                    visit.Serviced = false;
                    visit.StallSince = double.NaN;
                    visit.WaitingForMerge = false;
                }
                if (inStall)
                {
                    if (double.IsNaN(visit.StallSince))
                        visit.StallSince = time;
                    visit.Serviced |= time - visit.StallSince >= 0.5;
                }
                else
                {
                    visit.StallSince = double.NaN;
                }
                return false;
            }

            if (visit.InLane)
            {
                visit.InLane = false;
                visit.PitExitTime = time;
                visit.WaitingForMerge = visit.ObservedEntry && visit.Serviced &&
                    Math.Abs(PitPredictionMath.SignedDistance(pitExit, position)) <= BoundaryTolerance;
            }
            if (!visit.WaitingForMerge)
                return false;

            if (time - visit.Entry > 240 || time - visit.PitExitTime > 25)
            {
                visit.WaitingForMerge = false;
                return false;
            }

            double toMerge = PitPredictionMath.Wrap(merge - previousPosition);
            bool crossed = travel >= 0 && toMerge <= travel + 1e-9;
            // For the default geometry, the observed SDK pit-road edge is the
            // merge event. Its projected distance can already be past the catalog point.
            bool mergeAtPitExit = time == visit.PitExitTime && Math.Abs(merge - pitExit) < 1e-6;
            if (!crossed && !mergeAtPitExit)
                return false;

            visit.WaitingForMerge = false;
            if (timing == null || pace <= 0)
                return false;

            double duration = CrossingTime(previousTime, previousPosition, time, position, merge) - visit.Entry;
            double cleanDuration = PitPredictionMath.Wrap(timing.TimePhase(merge) - timing.TimePhase(entry)) * pace;
            loss = duration - cleanDuration;
            return loss >= 1 && loss <= 180;
        }

        private static double CrossingTime(double startTime, double startPosition, double endTime,
            double endPosition, double boundary)
        {
            double traveled = PitPredictionMath.SignedDistance(startPosition, endPosition);
            double toBoundary = PitPredictionMath.Wrap(boundary - startPosition);
            return traveled > 0 && toBoundary <= traveled
                ? startTime + (endTime - startTime) * toBoundary / traveled
                : endTime;
        }
    }

    public sealed class PitLossEstimate
    {
        public double Seconds { get; set; }
        public double Spread { get; set; }
        public int Samples { get; set; }
    }

    internal sealed class PitLossSamples
    {
        private const int SampleLimit = 12;
        private readonly List<double> _samples = new List<double>(SampleLimit);
        private readonly List<double> _sorted = new List<double>(SampleLimit);

        internal void Clear() => _samples.Clear();

        internal PitLossEstimate Add(double sample, int minimum)
        {
            if (_samples.Count == SampleLimit)
                _samples.RemoveAt(0);
            _samples.Add(sample);
            if (_samples.Count < minimum)
                return null;

            _sorted.Clear();
            _sorted.AddRange(_samples);
            _sorted.Sort();
            int midpoint = _sorted.Count / 2;
            double median = _sorted.Count % 2 == 0 ? (_sorted[midpoint - 1] + _sorted[midpoint]) / 2 : _sorted[midpoint];
            return new PitLossEstimate
            {
                Seconds = median,
                Spread = Math.Max(median - _sorted[0], _sorted[_sorted.Count - 1] - median),
                Samples = _sorted.Count
            };
        }
    }
}
