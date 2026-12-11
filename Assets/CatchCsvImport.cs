using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

public static class CatchCsvImport
{
    public static bool TryReadCsv(TextAsset asset, bool isAcceleration,
        out Dictionary<int, List<double>> times, out string error)
    {
        times = new Dictionary<int, List<double>>();
        error = null;
        if (asset == null)
        {
            error = "Add a position CSV to list its catches.";
            return false;
        }

        int rowNumber = 0;
        foreach (string line in asset.text.Split('\n'))
        {
            rowNumber++;
            string row = line.Trim().TrimStart('\uFEFF');
            if (row.Length == 0)
                continue;

            string[] fields = row.Split(',');
            if (rowNumber == 1 && string.Equals(fields[0], "catch", StringComparison.OrdinalIgnoreCase))
            {
                string xColumn = isAcceleration ? "ax" : "x";
                if (fields.Length >= 5 && fields[2].Trim().Equals(xColumn, StringComparison.OrdinalIgnoreCase))
                    continue;
                error = $"{asset.name} has an unexpected CSV header. Expected {xColumn} in column 3.";
                return false;
            }

            if ((fields.Length != 5 && !(isAcceleration && fields.Length == 6)) ||
                !int.TryParse(fields[0], out int id) ||
                !double.TryParse(fields[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double time) ||
                !double.IsFinite(time) || !fields.Skip(2).All(IsFiniteNumber))
            {
                error = $"{asset.name}, row {rowNumber} is invalid. Expected catch ID, timestamp, and numeric XYZ values.";
                return false;
            }

            if (!times.TryGetValue(id, out var catchTimes))
                times.Add(id, catchTimes = new List<double>());
            catchTimes.Add(time);
        }

        if (times.Count == 0)
        {
            error = $"{asset.name} contains no catch samples.";
            return false;
        }

        foreach (var catchTimes in times.Values)
            catchTimes.Sort();

        return true;
    }

    private static bool IsFiniteNumber(string value)
    {
        return float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
            && float.IsFinite(number);
    }
}
