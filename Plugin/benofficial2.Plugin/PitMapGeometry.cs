using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading.Tasks;

namespace benofficial2.Plugin
{
    // Uses the local SimHub track record. The existing dashboard still draws the map and live cars.
    internal sealed class PitMapGeometry
    {
        private string _layout;
        private double _length;
        private double _merge;
        private Task<PitMapPoint?> _lookup;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _retryAt;

        internal bool TryGetPosition(string layout, double length, double merge, out double x, out double y)
        {
            x = y = 0;
            if (_layout != layout || _length != length || _merge != merge)
            {
                _layout = layout;
                _length = length;
                _merge = merge;
                _lookup = null;
                _retryAt = 0;
            }
            if (_lookup != null && _lookup.Status == TaskStatus.RanToCompletion && _lookup.Result.HasValue)
            {
                PitMapPoint point = _lookup.Result.Value;
                x = point.X;
                y = point.Y;
                return true;
            }
            if ((_lookup == null || _lookup.IsCompleted) && _clock.ElapsedMilliseconds >= _retryAt)
            {
                _retryAt = _clock.ElapsedMilliseconds + 10000;
                _lookup = Task.Run(() => ReadLocalRecord(layout, length, merge));
            }
            return false;
        }

        private static PitMapPoint? ReadLocalRecord(string layout, double length, double merge)
        {
            if (string.IsNullOrWhiteSpace(layout) || layout.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                layout.Contains("/") || layout.Contains("\\"))
                return null;

            try
            {
                string baseDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PluginsData", "IRacing");
                string cloud = Path.Combine(baseDir, "MapRecordsCloud");
                var records = new List<string>();
                if (Directory.Exists(cloud) && length > 0)
                {
                    string prefix = layout + "-";
                    var closest = Directory.EnumerateFiles(cloud, "*.shtl")
                        .Select(path => new { Path = path, Name = Path.GetFileNameWithoutExtension(path) })
                        .Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        .Select(file => new { file.Path, Error = LengthError(file.Name.Substring(prefix.Length), length * 1000) })
                        .Where(file => file.Error <= length * 30)
                        .OrderBy(file => file.Error);
                    records.AddRange(closest.Select(file => file.Path));
                }
                records.Add(Path.Combine(baseDir, "MapRecords", layout + ".shtl"));
                foreach (string record in records)
                {
                    if (!File.Exists(record) || new FileInfo(record).Length == 0)
                        continue;
                    using (var file = new FileStream(record, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    using (var gzip = new GZipStream(file, CompressionMode.Decompress))
                    using (var reader = new StreamReader(gzip))
                    {
                        var geometry = JObject.Parse(reader.ReadToEnd())["CarCoordinates"] as JArray;
                        var point = Interpolate(geometry, merge);
                        if (point.HasValue)
                            return point;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                ex is Newtonsoft.Json.JsonException || ex is InvalidCastException || ex is FormatException ||
                ex is ArgumentException || ex is OverflowException)
            {
                // SimHub can be writing a record. Leave the marker hidden and try again later.
            }
            return null;
        }

        private static double LengthError(string value, double length) =>
            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double meters)
                ? Math.Abs(length - meters) : double.PositiveInfinity;

        internal static PitMapPoint? Interpolate(JArray geometry, double position)
        {
            if (geometry == null || position < 0 || position >= 1 || !PitPredictionMath.IsFinite(position))
                return null;

            var points = new List<PitMapPoint>(geometry.Count);
            foreach (var item in geometry.OfType<JObject>())
            {
                var coords = item["Value"] as JArray;
                if (coords == null || coords.Count < 3 || item["p"] == null)
                    continue;
                double p = item.Value<double>("p");
                double x = coords[0].Value<double>();
                double y = coords[2].Value<double>();
                if (p >= 0 && p <= 1 && PitPredictionMath.IsFinite(x) && PitPredictionMath.IsFinite(y))
                    points.Add(new PitMapPoint(p, x, y));
            }
            if (points.Count < 16)
                return null;
            points.Sort((left, right) => left.Position.CompareTo(right.Position));
            double minX = points.Min(point => point.X);
            double minY = points.Min(point => point.Y);
            double maxX = points.Max(point => point.X);
            double maxY = points.Max(point => point.Y);
            double span = Math.Max(maxX - minX, maxY - minY);
            if (span <= 0 || points[0].Position > 0.08 || points[points.Count - 1].Position < 0.92)
                return null;

            int highIndex = points.FindIndex(point => point.Position >= position);
            int lowIndex = highIndex <= 0 ? points.Count - 1 : highIndex - 1;
            var low = points[lowIndex];
            var high = points[highIndex < 0 ? 0 : highIndex];
            double lowPosition = highIndex == 0 ? low.Position - 1 : low.Position;
            double highPosition = highIndex < 0 ? high.Position + 1 : high.Position;
            double gap = highPosition - lowPosition;
            if (gap > 0.04)
                return null;
            double pct = gap > 0 ? (position - lowPosition) / gap : 0;
            double xAtMerge = low.X + (high.X - low.X) * pct;
            double yAtMerge = low.Y + (high.Y - low.Y) * pct;
            return new PitMapPoint(position, 0.5 + (xAtMerge - (minX + maxX) * 0.5) / span,
                0.5 + (yAtMerge - (minY + maxY) * 0.5) / span);
        }
    }

    internal struct PitMapPoint
    {
        internal PitMapPoint(double position, double x, double y)
        {
            Position = position;
            X = x;
            Y = y;
        }

        internal double Position { get; }
        internal double X { get; }
        internal double Y { get; }
    }
}
