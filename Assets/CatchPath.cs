using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

[RequireComponent(typeof(LineRenderer))]
public class CatchPath : MonoBehaviour
{
    public TextAsset samples;
    [SerializeField] private int catchId = 1;

    private void Start()
    {
        if (samples == null)
        {
            Debug.LogWarning("Assign catch_samples.csv in the Inspector.", this);
            return;
        }

        var points = new List<Vector3>();
        foreach (string row in samples.text.Split('\n'))
        {
            string[] fields = row.TrimEnd('\r').Split(',');
            if (fields.Length != 5 ||
                !int.TryParse(fields[0], out int id) ||
                id != catchId)
                continue;

points.Add(new Vector3(
    float.Parse(fields[2], CultureInfo.InvariantCulture), // X
    float.Parse(fields[3], CultureInfo.InvariantCulture), // Y
    0f));
        }

        foreach(Vector2 point in points)
        {
            print(point);
        }

        var line = GetComponent<LineRenderer>();
        line.useWorldSpace = false;
        line.widthMultiplier = 0.02f;
        line.positionCount = points.Count;
        line.SetPositions(points.ToArray());
    }
}
