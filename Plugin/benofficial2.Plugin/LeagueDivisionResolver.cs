/*
    benofficial2's Official Overlays
    Copyright (C) 2025-2026 benofficial2

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published by
    the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/

using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.IO;

namespace benofficial2.Plugin
{
    public class LeagueDivisionAccent
    {
        public string Division { get; set; } = string.Empty;
        public string Color { get; set; } = string.Empty;
        public string TextColor { get; set; } = string.Empty;
    }

    public class LeagueDivisionResolver
    {
        private const string DefaultDivision = "Default";

        private readonly Dictionary<string, string> _divisionByUserId = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _divisionByUserName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _divisionColors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        private string _sourcePath = string.Empty;
        private DateTime _sourceLastWriteTimeUtc = DateTime.MinValue;

        public bool Loaded { get; private set; } = false;
        public string SourcePath => _sourcePath;

        public LeagueDivisionResolver()
        {
            ResetDivisionColors();
        }

        public bool LoadFromFile(string path)
        {
            string normalizedPath = (path ?? string.Empty).Trim();
            if (normalizedPath.Length == 0)
            {
                Clear();
                return false;
            }

            DateTime lastWriteTimeUtc = DateTime.MinValue;
            try
            {
                normalizedPath = NormalizePath(normalizedPath);
                lastWriteTimeUtc = File.Exists(normalizedPath) ? File.GetLastWriteTimeUtc(normalizedPath) : DateTime.MinValue;

                if (string.Equals(_sourcePath, normalizedPath, StringComparison.OrdinalIgnoreCase) &&
                    _sourceLastWriteTimeUtc == lastWriteTimeUtc)
                {
                    return Loaded;
                }

                string json = File.ReadAllText(normalizedPath);
                LoadFromJson(json, normalizedPath);
                _sourceLastWriteTimeUtc = lastWriteTimeUtc;
                return Loaded;
            }
            catch (Exception ex)
            {
                Clear();
                _sourcePath = normalizedPath;
                _sourceLastWriteTimeUtc = lastWriteTimeUtc;
                SimHub.Logging.Current.Error($"Failed to load standings league colors from {normalizedPath}\n{ex.Message}");
                return false;
            }
        }

        public void LoadFromJson(string json, string sourcePath = "")
        {
            Clear();
            _sourcePath = (sourcePath ?? string.Empty).Trim();
            ResetDivisionColors();

            JObject root = JObject.Parse(json);

            if (root["division_colors"] is JObject divisionColors)
            {
                foreach (var colorEntry in divisionColors)
                {
                    string division = Normalize(colorEntry.Key);
                    string color = Normalize(colorEntry.Value?.Value<string>());
                    if (division.Length > 0 && IsValidHexColor(color))
                        _divisionColors[division] = color;
                }
            }

            if (root["drivers"] is JArray drivers)
            {
                foreach (JToken driverToken in drivers)
                {
                    string division = Normalize(driverToken["division"]?.Value<string>());
                    if (division.Length == 0)
                        continue;

                    string userId = Normalize(driverToken["id"]?.Value<string>());
                    if (userId.Length > 0)
                        _divisionByUserId[userId] = division;

                    string userName = Normalize(driverToken["name"]?.Value<string>());
                    if (userName.Length > 0)
                        _divisionByUserName[userName] = division;
                }
            }

            Loaded = _divisionByUserId.Count > 0 || _divisionByUserName.Count > 0;
        }

        public bool TryResolve(string userId, string userName, out LeagueDivisionAccent accent)
        {
            return TryResolve(userId, userName, string.Empty, out accent);
        }

        public bool TryResolve(string userId, string userName, string defaultDivision, out LeagueDivisionAccent accent)
        {
            accent = null;

            string division = string.Empty;
            string normalizedUserId = Normalize(userId);
            if (normalizedUserId.Length > 0)
                _divisionByUserId.TryGetValue(normalizedUserId, out division);

            if (string.IsNullOrEmpty(division))
            {
                string normalizedUserName = Normalize(userName);
                if (normalizedUserName.Length > 0)
                    _divisionByUserName.TryGetValue(normalizedUserName, out division);
            }

            if (string.IsNullOrEmpty(division))
            {
                division = Normalize(defaultDivision);
                if (division.Length == 0)
                    return false;

                if (string.Equals(division, DefaultDivision, StringComparison.OrdinalIgnoreCase))
                {
                    // Keep the division for ranking and retain the car-class colors.
                    accent = new LeagueDivisionAccent { Division = division };
                    return true;
                }
            }

            string color = GetDivisionColor(division);
            accent = new LeagueDivisionAccent
            {
                Division = division,
                Color = color,
                TextColor = GetReadableTextColor(color)
            };
            return true;
        }

        public void Clear()
        {
            Loaded = false;
            _sourcePath = string.Empty;
            _sourceLastWriteTimeUtc = DateTime.MinValue;
            _divisionByUserId.Clear();
            _divisionByUserName.Clear();
            ResetDivisionColors();
        }

        public static bool IsValidHexColor(string color)
        {
            color = Normalize(color);
            if (!color.StartsWith("#") || (color.Length != 7 && color.Length != 9))
                return false;

            for (int i = 1; i < color.Length; i++)
            {
                char c = color[i];
                bool valid = (c >= '0' && c <= '9') ||
                    (c >= 'a' && c <= 'f') ||
                    (c >= 'A' && c <= 'F');

                if (!valid)
                    return false;
            }

            return true;
        }

        public static string GetReadableTextColor(string backgroundColor)
        {
            string color = Normalize(backgroundColor);
            if (!IsValidHexColor(color))
                return "#000000";

            // League Overlay colors are #RRGGBB or #RRGGBBAA; trailing alpha does not affect contrast.
            int r = Convert.ToInt32(color.Substring(1, 2), 16);
            int g = Convert.ToInt32(color.Substring(3, 2), 16);
            int b = Convert.ToInt32(color.Substring(5, 2), 16);

            double luminance = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
            return luminance > 0.55 ? "#000000" : "#FFFFFF";
        }

        private string GetDivisionColor(string division)
        {
            if (!string.IsNullOrEmpty(division) && _divisionColors.TryGetValue(division, out string color))
                return color;

            if (_divisionColors.TryGetValue(DefaultDivision, out string defaultColor))
                return defaultColor;

            return "#FFFFFF";
        }

        private void ResetDivisionColors()
        {
            _divisionColors.Clear();
            _divisionColors["Pro"] = "#E57A00";
            _divisionColors["ProAm"] = "#FE00FF";
            _divisionColors["Am"] = "#329BE0";
            _divisionColors["Rookie"] = "#C60000";
            _divisionColors[DefaultDivision] = "#C5C5C5";
        }

        private static string NormalizePath(string path)
        {
            path = Environment.ExpandEnvironmentVariables(path);
            if (path == "~" || path.StartsWith("~" + Path.DirectorySeparatorChar) || path.StartsWith("~" + Path.AltDirectorySeparatorChar))
            {
                string homePath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                path = Path.Combine(homePath, path.Substring(1).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
            return Path.GetFullPath(path);
        }

        private static string Normalize(string value)
        {
            return (value ?? string.Empty).Trim();
        }
    }
}
