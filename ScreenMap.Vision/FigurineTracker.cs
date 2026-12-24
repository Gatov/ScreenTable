using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenCvSharp;

namespace ScreenMap.Vision;

/// <param name="Id">Stays the same for as long as the mini is tracked.</param>
/// <param name="Crop">The mini's latest picture, or null. Owned by the tracker.</param>
public readonly record struct TrackedFigurine(int Id, FigurineDetection Detection, Mat Crop);

/// <summary>
/// Turns the detections of separate frames into minis that stay put: a flash of glare never shows up,
/// a mini missed for a moment does not vanish, and a standing one does not jitter.
/// Works in screen coordinates, because minis stay on the screen while the map moves under them.
/// </summary>
public sealed class FigurineTracker : IDisposable
{
    private const int SightingsToConfirm = 2;
    private const int MissesAllowed = 2;
    // Movement below this part of the radius is measurement noise.
    private const float JitterFrac = 0.25f;
    private const float JitterWeight = 0.3f;

    private sealed class Track
    {
        public int Id;
        public FigurineDetection Detection;
        public Mat Crop;
        public int Sightings;
        public int Misses;
        public bool Confirmed => Sightings >= SightingsToConfirm;
    }

    private readonly List<Track> _tracks = new();
    private int _nextId = 1;

    /// <summary>False while a mini has only just appeared or is missing, so another look would help.</summary>
    public bool Settled => _tracks.TrueForAll(t => t.Confirmed && t.Misses == 0);

    /// <summary>Takes in the detections of one frame and returns the minis now on the table.</summary>
    /// <param name="crops">Pictures matching <paramref name="detections"/>, or null. They are copied.</param>
    /// <param name="cellPx">Size of a grid cell in detection pixels, or 0 if unknown.</param>
    public TrackedFigurine[] Update(FigurineDetection[] detections, Mat[] crops, float cellPx)
    {
        var pairs = from track in _tracks
                    from index in Enumerable.Range(0, detections.Length)
                    let distance = Distance(track.Detection.Center, detections[index].Center)
                    where distance <= Math.Max(1.5f * cellPx, 2 * track.Detection.Radius)
                    orderby distance
                    select (track, index);
        var seenTracks = new HashSet<Track>();
        var usedDetections = new HashSet<int>();
        foreach (var (track, index) in pairs.ToArray())
        {
            if (seenTracks.Contains(track) || usedDetections.Contains(index)) continue;
            seenTracks.Add(track);
            usedDetections.Add(index);
            track.Detection = Steady(track.Detection, detections[index]);
            track.Sightings++;
            track.Misses = 0;
            SetCrop(track, crops, index);
        }

        foreach (var track in _tracks)
            if (!seenTracks.Contains(track)) track.Misses++;
        foreach (var gone in _tracks.FindAll(t => t.Misses > (t.Confirmed ? MissesAllowed : 0)))
        {
            gone.Crop?.Dispose();
            _tracks.Remove(gone);
        }

        for (int i = 0; i < detections.Length; i++)
        {
            if (usedDetections.Contains(i)) continue;
            var track = new Track { Id = _nextId++, Detection = detections[i], Sightings = 1 };
            SetCrop(track, crops, i);
            _tracks.Add(track);
        }

        return _tracks.Where(t => t.Confirmed)
            .Select(t => new TrackedFigurine(t.Id, t.Detection, t.Crop)).ToArray();
    }

    private static FigurineDetection Steady(FigurineDetection old, FigurineDetection seen)
    {
        if (Distance(old.Center, seen.Center) > JitterFrac * old.Radius) return seen;
        float Blend(float a, float b) => a + (b - a) * JitterWeight;
        return new FigurineDetection(
            new PointF(Blend(old.Center.X, seen.Center.X), Blend(old.Center.Y, seen.Center.Y)),
            Blend(old.Radius, seen.Radius), seen.Score);
    }

    private static void SetCrop(Track track, Mat[] crops, int index)
    {
        track.Crop?.Dispose();
        track.Crop = crops != null && index < crops.Length && crops[index] != null && !crops[index].Empty()
            ? crops[index].Clone()
            : null;
    }

    private static float Distance(PointF a, PointF b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    public void Dispose()
    {
        foreach (var track in _tracks) track.Crop?.Dispose();
        _tracks.Clear();
    }
}
