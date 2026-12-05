using GameReaderCommon;
using SimHub.Plugins;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace benofficial2.Plugin
{
    public sealed class PitRejoinSettings : ModuleSettings
    {
        public bool Enabled { get; set; } = true;
        public bool UseManualPitLoss { get; set; }
        public ModuleSettingFloat ManualPitLossSeconds { get; set; } = new ModuleSettingFloat(35);
        public int ForecastLaps { get; set; } = 5;
        public bool LogObservedRejoins { get; set; }
        public Dictionary<string, PitLossEstimate> SavedLosses { get; set; } = new Dictionary<string, PitLossEstimate>();
        public Dictionary<string, double> MergeOverrides { get; set; } = new Dictionary<string, double>();
    }

    internal struct PitDriverRow
    {
        internal string Number;
        internal string Name;
        internal string Color;
        internal double? Gap;
        internal int LapDifference;
    }

    internal struct PitForecastRow
    {
        internal int Lap;
        internal int Overall;
        internal int InClass;
        internal double? Ahead;
        internal double? Behind;
        internal double? CleanAir;
        internal string Traffic;
        internal string Confidence;
        internal bool IsFuelFeasible;
        internal bool InWindow;
        internal double FuelToAdd;
    }

    internal sealed class PitRejoinDisplay
    {
        internal string Status;
        internal string FuelStatus;
        internal string LossSource;
        internal string FuelUnits;
        internal bool Active;
        internal bool Valid;
        internal bool WindowOpen;
        internal double? PitLoss;
        internal double? TimeUntilExit;
        internal double? MergePosition;
        internal double? Fuel;
        internal double? FuelLaps;
        internal double? FuelToAdd;
        internal double? MapX;
        internal double? MapY;
        internal int RecommendedLap;
        internal readonly PitDriverRow[] Ahead = new PitDriverRow[PitRejoinModule.RowsPerSide];
        internal readonly PitDriverRow[] Behind = new PitDriverRow[PitRejoinModule.RowsPerSide];
        internal readonly PitForecastRow[] Forecasts = new PitForecastRow[PitRejoinModule.MaxForecasts];
    }

    public sealed class PitRejoinModule : PluginModuleBase
    {
        internal const int RowsPerSide = 3;
        internal const int MaxForecasts = 8;
        private const uint PitForecastUnsafeFlags = 0x0000C719; // Caution, caution waving, pre-green, red, yellow and checkered.
        private const uint BeforeGreenLights = 0x60000000;

        private readonly PitLossTracker _tracker = new PitLossTracker();
        private readonly PitLossSamples _fieldSamples = new PitLossSamples();
        private readonly PitLossSamples _ownSamples = new PitLossSamples();
        private readonly Dictionary<string, TrackTimingProfile> _profiles = new Dictionary<string, TrackTimingProfile>();
        private readonly List<PitOpponent> _opponents = new List<PitOpponent>(64);
        private readonly PitProjection _projection = new PitProjection();
        private readonly PitProjection _sensitivity = new PitProjection();
        private readonly PitMapGeometry _map = new PitMapGeometry();
        private TrackModule _track;
        private DriverModule _drivers;
        private SessionModule _session;
        private StandingsModule _standings;
        private FuelCalcModule _fuel;
        private RelativeModule _relative;
        private volatile PitRejoinDisplay _display = new PitRejoinDisplay();
        private double _lastVisitUpdate = double.NegativeInfinity;
        private double _lastForecast = double.NegativeInfinity;
        private double _nextProfileRefresh;
        private string _layout;
        private string _car;
        private int _playerClass;
        private double _entry = -1;
        private double _pitExit = -1;
        private double _merge = -1;
        private double _logExpectedExit;
        private int _logExpectedLap;
        private int _logAheadIndex = -1;
        private int _logBehindIndex = -1;
        private double? _logExpectedAhead;
        private double? _logExpectedBehind;
        private int _logExpectedOverall;
        private int _logExpectedInClass;
        private bool _diagnosticPitStarted;
        private bool _diagnosticExitedLane;

        public PitRejoinSettings Settings { get; private set; }
        public override int UpdatePriority => 110;

        public override void Init(PluginManager pluginManager, benofficial2 plugin)
        {
            _track = plugin.GetModule<TrackModule>();
            _session = plugin.GetModule<SessionModule>();
            _drivers = plugin.GetModule<DriverModule>();
            _standings = plugin.GetModule<StandingsModule>();
            _fuel = plugin.GetModule<FuelCalcModule>();
            _relative = plugin.GetModule<RelativeModule>();
            Settings = plugin.ReadCommonSettings("PitRejoinSettings", () => new PitRejoinSettings());
            Settings.SavedLosses = Settings.SavedLosses ?? new Dictionary<string, PitLossEstimate>();
            Settings.MergeOverrides = Settings.MergeOverrides ?? new Dictionary<string, double>();

            plugin.AttachDelegate("PitRejoin.Active", () => _display.Active);
            plugin.AttachDelegate("PitRejoin.Valid", () => _display.Valid);
            plugin.AttachDelegate("PitRejoin.Status", () => _display.Status);
            plugin.AttachDelegate("PitRejoin.PitLoss", () => _display.PitLoss);
            plugin.AttachDelegate("PitRejoin.LossSource", () => _display.LossSource);
            plugin.AttachDelegate("PitRejoin.TimeUntilExit", () => _display.TimeUntilExit);
            plugin.AttachDelegate("PitRejoin.MergePosition", () => _display.MergePosition);
            plugin.AttachDelegate("PitRejoin.PitWindowOpen", () => _display.WindowOpen);
            plugin.AttachDelegate("PitRejoin.MapX", () => _display.MapX);
            plugin.AttachDelegate("PitRejoin.MapY", () => _display.MapY);
            plugin.AttachDelegate("PitStrategy.FuelStatus", () => _display.FuelStatus);
            plugin.AttachDelegate("PitStrategy.Fuel", () => _display.Fuel);
            plugin.AttachDelegate("PitStrategy.FuelLaps", () => _display.FuelLaps);
            plugin.AttachDelegate("PitStrategy.FuelToAdd", () => _display.FuelToAdd);
            plugin.AttachDelegate("PitStrategy.FuelUnits", () => _display.FuelUnits);
            plugin.AttachDelegate("PitStrategy.RecommendedLap", () => _display.RecommendedLap);
            for (int i = 0; i < RowsPerSide; i++)
            {
                int index = i;
                AttachRow(plugin, $"PitRejoin.Ahead{i + 1:00}", () => _display.Ahead[index]);
                AttachRow(plugin, $"PitRejoin.Behind{i + 1:00}", () => _display.Behind[index]);
            }
            for (int i = 0; i < MaxForecasts; i++)
            {
                int index = i;
                string name = $"PitStrategy.Forecast{i + 1:00}";
                plugin.AttachDelegate(name + ".Lap", () => _display.Forecasts[index].Lap);
                plugin.AttachDelegate(name + ".Overall", () => _display.Forecasts[index].Overall);
                plugin.AttachDelegate(name + ".InClass", () => _display.Forecasts[index].InClass);
                plugin.AttachDelegate(name + ".GapAhead", () => _display.Forecasts[index].Ahead);
                plugin.AttachDelegate(name + ".GapBehind", () => _display.Forecasts[index].Behind);
                plugin.AttachDelegate(name + ".CleanAir", () => _display.Forecasts[index].CleanAir);
                plugin.AttachDelegate(name + ".Traffic", () => _display.Forecasts[index].Traffic);
                plugin.AttachDelegate(name + ".Confidence", () => _display.Forecasts[index].Confidence);
                plugin.AttachDelegate(name + ".FuelFeasible", () => _display.Forecasts[index].IsFuelFeasible);
                plugin.AttachDelegate(name + ".InWindow", () => _display.Forecasts[index].InWindow);
                plugin.AttachDelegate(name + ".FuelToAdd", () => _display.Forecasts[index].FuelToAdd);
            }
        }

        private static void AttachRow(benofficial2 plugin, string name, Func<PitDriverRow> row)
        {
            plugin.AttachDelegate(name + ".Number", () => row().Number);
            plugin.AttachDelegate(name + ".Name", () => row().Name);
            plugin.AttachDelegate(name + ".Color", () => row().Color);
            plugin.AttachDelegate(name + ".Gap", () => row().Gap);
            plugin.AttachDelegate(name + ".LapDifference", () => row().LapDifference);
        }

        public override void DataUpdate(PluginManager pluginManager, benofficial2 plugin, ref GameData data)
        {
            double now = _session.State.SessionTime.TotalSeconds;
            Driver player = _drivers.GetPlayerDriver();
            string layout = data.NewData.TrackId ?? string.Empty;
            double entry = _track.PitlaneEntryTrackPct;
            double pitExit = _track.PitlaneExitTrackPct;
            double merge = Settings.MergeOverrides.TryGetValue(layout, out double configured) && IsFraction(configured)
                ? configured : pitExit;
            if (_session.State.SessionChanged || layout != _layout || player?.CarId != _car ||
                player?.CarClassId != _playerClass || entry != _entry || pitExit != _pitExit || merge != _merge)
            {
                _layout = layout;
                _car = player?.CarId;
                _playerClass = player?.CarClassId ?? -1;
                _entry = entry;
                _pitExit = pitExit;
                _merge = merge;
                _tracker.Clear();
                _fieldSamples.Clear();
                _ownSamples.Clear();
                _profiles.Clear();
                _nextProfileRefresh = now;
                _lastVisitUpdate = _lastForecast = double.NegativeInfinity;
                _logExpectedLap = 0;
                _diagnosticPitStarted = _diagnosticExitedLane = false;
                _display = new PitRejoinDisplay();
            }

            bool active = Settings.Enabled && _session.Race && !_session.RaceFinished &&
                !_session.ReplayPlaying && !_session.SessionScreen && player != null;
            if (!active || !_session.RaceStarted || !IsGreen(ref data))
            {
                _tracker.Clear();
                _logExpectedLap = 0;
                _diagnosticPitStarted = _diagnosticExitedLane = false;
                SetStatus(active, "Waiting for green-flag racing");
                return;
            }
            if (!IsFraction(entry) || !IsFraction(pitExit) || !IsFraction(merge) ||
                PitPredictionMath.Wrap(merge - entry) < 0.002 || PitPredictionMath.Wrap(merge - entry) > 0.5 ||
                PitPredictionMath.Wrap(merge - entry) + 1e-7 < PitPredictionMath.Wrap(pitExit - entry))
            {
                SetStatus(true, "Learning pit entry and exit");
                return;
            }

            if (now >= _nextProfileRefresh)
            {
                _nextProfileRefresh = now + 2;
                _profiles.Clear();
                foreach (Driver driver in _drivers.Drivers.Values)
                {
                    if (!string.IsNullOrEmpty(driver.CarId) && !_profiles.ContainsKey(driver.CarId))
                        _profiles.Add(driver.CarId, _relative.TimingCache.CreateTimingProfile(driver.CarId, now));
                }
            }
            TrackTimingProfile playerTiming = TimingFor(player);
            if (now - _lastVisitUpdate >= 0.095)
            {
                ObserveStops(now, player);
                _lastVisitUpdate = now;
            }
            bool playerOnTrack = IsCirculating(player);
            if (!playerOnTrack)
            {
                SetStatus(true, "Waiting for the player to be on track");
                return;
            }
            if (now - _lastForecast < 0.32)
                return;
            _lastForecast = now;

            double playerPace = Pace(player, out bool playerPaceFallback);
            if (playerTiming == null || playerPace <= 0)
            {
                SetStatus(true, "Learning track timing");
                return;
            }

            double progress = player.CurrentLapHighPrecisionRaw;
            double leadDistance = 10.0 / Math.Max(1000, _track.TrackLength * 1000);
            double nextEntry = PitPredictionMath.NextEntry(progress, entry, leadDistance);
            var fuel = FuelFor(player, progress, nextEntry, ref data);
            var display = new PitRejoinDisplay
            {
                Active = true,
                MergePosition = merge,
                WindowOpen = fuel.IsOpenFor(nextEntry),
                FuelStatus = FuelStatus(fuel, nextEntry),
                Fuel = fuel.Known ? (double?)fuel.Fuel : null,
                FuelLaps = fuel.Known ? (double?)Math.Max(0, (fuel.Fuel - fuel.Reserve) / fuel.Burn) : null,
                FuelToAdd = fuel.IsOpenFor(nextEntry) ? (double?)fuel.FuelToAdd(nextEntry) : null,
                FuelUnits = _fuel.Units
            };
            PitLossEstimate estimate = GetLoss(out string source);
            if (estimate == null)
            {
                display.Status = Settings.UseManualPitLoss ? "Enter a valid manual pit loss" : "Learning pit loss";
                _display = display;
                return;
            }

            display.PitLoss = estimate.Seconds;
            display.LossSource = source;
            BuildOpponents(player, playerTiming, out int unknownOverall, out int unknownClass);
            double bestScore = double.NegativeInfinity;
            int laps = Math.Max(1, Math.Min(Settings.ForecastLaps, MaxForecasts));
            for (int i = 0; i < laps; i++)
            {
                double candidate = nextEntry + i;
                double playerMerge = Math.Floor(candidate) + merge + (merge < entry ? 1 : 0);
                if (fuel.Known && playerMerge >= fuel.Finish)
                    break;

                double eta = PitPredictionMath.TimeToMerge(playerTiming, playerPace, progress, candidate, merge, estimate.Seconds);
                PitProjection.Project(_projection, _opponents, player.CarClassId, merge, playerMerge, eta, unknownOverall, unknownClass);
                double? ahead = FirstGap(_projection.Ahead);
                double? behind = FirstGap(_projection.Behind);
                bool uncertain = estimate.Spread >= 1 && NeighborsChange(player.CarClassId, playerMerge, eta,
                    estimate.Spread, unknownOverall, unknownClass);
                bool low = uncertain || _opponents.Count == 0 ||
                    unknownOverall > Math.Max(1, _opponents.Count / 3) || eta > playerPace * 3;
                bool medium = unknownOverall > 0 || playerPaceFallback || _projection.FallbackCount > 0 ||
                    eta > playerPace * 1.5 || estimate.Samples < 3 || estimate.Spread >= 2;
                bool inWindow = fuel.IsOpenFor(candidate);
                string traffic = Traffic(ahead, behind, unknownOverall);
                display.Forecasts[i] = new PitForecastRow
                {
                    Lap = (int)Math.Floor(candidate) + 1,
                    Overall = _projection.Overall,
                    InClass = _projection.InClass,
                    Ahead = ahead,
                    Behind = behind.HasValue ? -behind : null,
                    CleanAir = ahead - behind,
                    Traffic = traffic,
                    Confidence = low ? "Low" : medium ? "Medium" : "High",
                    IsFuelFeasible = fuel.CanReach(candidate),
                    InWindow = inWindow,
                    FuelToAdd = inWindow ? fuel.FuelToAdd(candidate) : 0
                };

                if (i == 0)
                {
                    display.Valid = true;
                    display.TimeUntilExit = eta;
                    display.Status = "Next pit entry";
                    CopyRows(display.Ahead, _projection.Ahead);
                    CopyRows(display.Behind, _projection.Behind);
                    RememberForecast(now, display.Forecasts[i], eta, _projection, player.Lap);
                }

                if (inWindow && !low && traffic != "Unknown")
                {
                    double score = 2 * Math.Min(ahead ?? 12, 12) + Math.Min(-behind ?? 8, 8) - i - (medium ? 2 : 0);
                    if (score > bestScore)
                    {
                        bestScore = score;
                        display.RecommendedLap = display.Forecasts[i].Lap;
                    }
                }
            }
            if (!display.Valid)
            {
                display.WindowOpen = false;
                display.FuelStatus = display.Status = "Next rejoin is beyond the finish";
                display.FuelToAdd = null;
            }
            if (display.Valid && display.WindowOpen && _map.TryGetPosition(layout, _track.TrackLength, merge, out double x, out double y))
            {
                display.MapX = x;
                display.MapY = y;
            }
            _display = display;
        }

        private void ObserveStops(double now, Driver player)
        {
            foreach (Driver driver in _drivers.Drivers.Values)
            {
                bool playerCar = driver.CarIdx == player.CarIdx;
                if (driver.IsPaceCar || driver.IsSpectator || !driver.HasTrackTelemetry ||
                    !driver.IsConnected || driver.Towing || driver.CarClassId != player.CarClassId)
                {
                    _tracker.Remove(driver.CarIdx);
                    if (playerCar)
                        _logExpectedLap = 0;
                    continue;
                }

                bool inLane = driver.InPit || driver.InPitBox;
                if (playerCar && !inLane && _diagnosticPitStarted)
                    _diagnosticExitedLane = true;
                if (playerCar && inLane && (!_diagnosticPitStarted || _diagnosticExitedLane))
                {
                    _diagnosticPitStarted = true;
                    _diagnosticExitedLane = false;
                    if (driver.Lap != _logExpectedLap && driver.Lap != _logExpectedLap + 1)
                        _logExpectedLap = 0;
                }
                double pace = Pace(driver, out _);
                if (!_tracker.Observe(driver.CarIdx, now, driver.TrackPositionPercent, inLane,
                    driver.InPitBox, _entry, _pitExit, _merge, pace, TimingFor(driver), out double loss))
                    continue;

                var sample = playerCar ? _ownSamples.Add(loss, 3) : _fieldSamples.Add(loss, 3);
                if (sample != null)
                    Settings.SavedLosses[LossKey(playerCar)] = sample;
                if (playerCar)
                {
                    LogObservedRejoin(now, loss, player);
                    _diagnosticPitStarted = _diagnosticExitedLane = false;
                }
            }
        }

        private void BuildOpponents(Driver player, TrackTimingProfile playerTiming, out int unknownOverall, out int unknownClass)
        {
            _opponents.Clear();
            unknownOverall = unknownClass = 0;
            foreach (Driver driver in _drivers.Drivers.Values)
            {
                if (driver.CarIdx == player.CarIdx || driver.IsPaceCar || driver.IsSpectator)
                    continue;
                var ownTiming = TimingFor(driver);
                var timing = ownTiming ?? playerTiming;
                double pace = Pace(driver, out bool fallback);
                if (!IsCirculating(driver) || pace <= 0 || timing == null)
                {
                    // Inactive competitors might still be ahead in the classified race order.
                    if (driver.IsConnected || (driver.Position > 0 &&
                        (driver.LapsCompleted >= player.LapsCompleted || driver.Position < player.Position)))
                    {
                        unknownOverall++;
                        if (driver.CarClassId == player.CarClassId)
                            unknownClass++;
                    }
                    continue;
                }
                _opponents.Add(new PitOpponent
                {
                    CarIndex = driver.CarIdx,
                    ClassId = driver.CarClassId,
                    Progress = driver.CurrentLapHighPrecisionRaw,
                    Timing = timing,
                    Pace = pace,
                    Fallback = fallback || ownTiming == null
                });
            }
        }

        private PitFuelWindow FuelFor(Driver player, double progress, double entry, ref GameData data)
        {
            if (!RawDataHelper.TryGetTelemetryData<double>(ref data, out double liters, "FuelLevel"))
                return default;

            int estimatedLaps = _session.SessionLapsTotal;
            int classIndex = _standings.LiveClassLeaderboards.FindIndex(group => group.CarClassId == player.CarClassId);
            if (classIndex >= 0 && classIndex < _standings.CarClasses.Count)
                estimatedLaps = _standings.CarClasses[classIndex].EstimatedTotalLaps;
            double finish = Math.Max(0, estimatedLaps - Math.Max(0, player.LapsToClassLeader));
            double fuelBufferLaps = _session.Oval ? _fuel.Settings.ExtraRaceLapsOval.Value : _fuel.Settings.ExtraRaceLaps.Value;
            double burn = Math.Max(_fuel.ConsumptionPerLapSafe, _fuel.ConsumptionPerLapRecent);
            double reserve = _fuel.Settings.FuelReserveLiters.Value * _fuel.ConvertFromLiters;
            double extraDistanceLaps = _track.TrackLength > Constants.DistanceEpsilon
                ? _fuel.Settings.ExtraDistance.Value / _track.TrackLength : 0;
            double finishAllowance = Math.Max(0, fuelBufferLaps + extraDistanceLaps) * burn;
            double extraPerStop = Math.Max(0, _fuel.Settings.ExtraFuelPerStopLiters.Value) * _fuel.ConvertFromLiters;
            return PitFuelWindow.Calculate(progress, entry, finish, liters * _fuel.ConvertFromLiters, burn,
                _fuel.MaxFuelAllowed, reserve, finishAllowance, extraPerStop,
                PitPredictionMath.Wrap(_merge - _entry));
        }

        private static string FuelStatus(PitFuelWindow fuel, double nextEntry)
        {
            if (!fuel.Known)
                return "Learning fuel window";
            if (!fuel.StopNeeded)
                return "Fuel to finish";
            if (nextEntry >= fuel.EntryDeadline)
                return "Next rejoin is beyond the finish";
            if (!fuel.CanReach(nextEntry))
                return "Next entry below fuel reserve";
            if (fuel.MinimumStops == 0)
                return "No feasible fuel plan";
            return fuel.IsOpenFor(nextEntry) ? $"Window open · closes L{Math.Floor(fuel.LatestEntry) + 1:0}" : "Pit window closed";
        }

        private PitLossEstimate GetLoss(out string source)
        {
            if (Settings.UseManualPitLoss)
            {
                source = "Manual";
                double seconds = Settings.ManualPitLossSeconds.Value;
                return ValidLoss(seconds) ? new PitLossEstimate { Seconds = seconds } : null;
            }

            foreach (bool personal in new[] { true, false })
            {
                if (Settings.SavedLosses.TryGetValue(LossKey(personal), out var estimate) &&
                    estimate != null && ValidLoss(estimate.Seconds) && PitPredictionMath.IsFinite(estimate.Spread) &&
                    estimate.Spread >= 0 && estimate.Samples >= 3)
                {
                    source = personal ? "Observed player stops" : "Observed class stops";
                    return estimate;
                }
            }
            source = null;
            return null;
        }

        private string LossKey(bool personal) => string.Format(CultureInfo.InvariantCulture, "{0}|{1:F5}|{2:F5}|{3}",
            _layout, _entry, _merge, personal ? "car:" + _car : "class:" + _playerClass);

        private TrackTimingProfile TimingFor(Driver driver) => !string.IsNullOrEmpty(driver.CarId) &&
            _profiles.TryGetValue(driver.CarId, out var timing) ? timing : null;

        private static double Pace(Driver driver, out bool fallback)
        {
            double pace = driver.AvgLapTime.GetAverageLapTime().TotalSeconds;
            fallback = !ValidPace(pace);
            if (fallback)
            {
                pace = driver.BestLapTime.TotalSeconds;
                if (!ValidPace(pace))
                    pace = driver.CarClassEstLapTime;
            }
            return ValidPace(pace) ? pace : 0;
        }

        private static bool ValidPace(double value) => value >= 8 && value <= 1200;
        private static bool ValidLoss(double value) => value > 0 && value <= 180;
        private static bool IsFraction(double value) => value >= 0 && value < 1;

        private static bool IsCirculating(Driver driver) => driver.HasTrackTelemetry &&
            driver.CurrentLapHighPrecisionRaw >= 0 && driver.TrackSurface == TrackLoc.OnTrack &&
            !driver.InPit && !driver.InPitBox && !driver.Towing;

        private static bool IsGreen(ref GameData data)
        {
            bool hasFlags = RawDataHelper.TryGetTelemetryData<int>(ref data, out int signedFlags, "SessionFlags");
            uint flags = unchecked((uint)signedFlags);
            if (!hasFlags)
                hasFlags = RawDataHelper.TryGetTelemetryData<uint>(ref data, out flags, "SessionFlags");
            return hasFlags && (flags & (PitForecastUnsafeFlags | BeforeGreenLights)) == 0 &&
                data.NewData.Flag_Yellow == 0 && data.NewData.Flag_Checkered == 0;
        }

        private void SetStatus(bool active, string status)
        {
            if (_display.Active != active || _display.Status != status || _display.Valid)
                _display = new PitRejoinDisplay { Active = active, Status = status };
        }

        private bool NeighborsChange(int carClass, double playerMerge, double eta, double spread,
            int unknownOverall, int unknownClass)
        {
            double bound = spread;
            PitProjection.Project(_sensitivity, _opponents, carClass, _merge, playerMerge, Math.Max(0, eta - bound),
                unknownOverall, unknownClass);
            if (DifferentNeighbors())
                return true;
            PitProjection.Project(_sensitivity, _opponents, carClass, _merge, playerMerge, eta + bound,
                unknownOverall, unknownClass);
            return DifferentNeighbors();
        }

        private bool DifferentNeighbors() => FirstCar(_sensitivity.Ahead) != FirstCar(_projection.Ahead) ||
            FirstCar(_sensitivity.Behind) != FirstCar(_projection.Behind);

        private static int FirstCar(List<PitNeighbor> rows) => rows.Count == 0 ? -1 : rows[0].CarIndex;
        private static double? FirstGap(List<PitNeighbor> rows) => rows.Count == 0 ? (double?)null : rows[0].Gap;

        private static string Traffic(double? ahead, double? behind, int unknown)
        {
            if (ahead < 2 || behind > -1.5)
                return "Heavy";
            if (ahead < 5 || behind > -3)
                return "Moderate";
            return unknown == 0 && (ahead.HasValue || behind.HasValue) ? "Clear" : "Unknown";
        }

        private void CopyRows(PitDriverRow[] rows, List<PitNeighbor> neighbors)
        {
            for (int i = 0; i < Math.Min(rows.Length, neighbors.Count); i++)
            {
                var neighbor = neighbors[i];
                Driver driver = _drivers.GetDriver(neighbor.CarIndex);
                if (driver == null)
                    continue;
                rows[i] = new PitDriverRow
                {
                    Number = driver.CarNumber,
                    Name = driver.Name,
                    Color = string.IsNullOrEmpty(driver.StandingsRowAccentColor) ? driver.CarClassColor : driver.StandingsRowAccentColor,
                    Gap = neighbor.Gap,
                    LapDifference = neighbor.LapDifference
                };
            }
        }

        private void RememberForecast(double now, PitForecastRow row, double eta, PitProjection projection, int currentLap)
        {
            if (!Settings.LogObservedRejoins || row.Lap != currentLap ||
                (_diagnosticPitStarted && _diagnosticExitedLane && _logExpectedLap > 0))
                return;
            _logExpectedLap = row.Lap;
            _logExpectedExit = now + eta;
            _logAheadIndex = FirstCar(projection.Ahead);
            _logBehindIndex = FirstCar(projection.Behind);
            _logExpectedAhead = row.Ahead;
            _logExpectedBehind = row.Behind;
            _logExpectedOverall = row.Overall;
            _logExpectedInClass = row.InClass;
        }

        private void LogObservedRejoin(double now, double loss, Driver player)
        {
            if (!Settings.LogObservedRejoins || _logExpectedLap == 0)
                return;
            TrackTimingProfile profile = TimingFor(player);
            BuildOpponents(player, profile, out int unknownOverall, out int unknownClass);
            PitProjection.Project(_sensitivity, _opponents, player.CarClassId, _merge,
                player.CurrentLapHighPrecisionRaw, 0, unknownOverall, unknownClass);
            SimHub.Logging.Current.Info($"Pit rejoin {_layout} lap {_logExpectedLap}: observed loss {loss:F1}s, " +
                $"exit timing error {now - _logExpectedExit:+0.0;-0.0;0.0}s; " +
                $"ahead car {_logAheadIndex}/{FirstCar(_sensitivity.Ahead)} gap {_logExpectedAhead:F1}/{FirstGap(_sensitivity.Ahead):F1}s, " +
                $"behind car {_logBehindIndex}/{FirstCar(_sensitivity.Behind)} gap {_logExpectedBehind:F1}/{-FirstGap(_sensitivity.Behind):F1}s, " +
                $"overall {_logExpectedOverall}/{_sensitivity.Overall}, class {_logExpectedInClass}/{_sensitivity.InClass} (forecast/observed)");
            _logExpectedLap = 0;
        }

        public override void End(PluginManager pluginManager, benofficial2 plugin)
        {
            plugin.SaveCommonSettings("PitRejoinSettings", Settings);
        }
    }
}
