using System.Collections.Generic;
using Singularity.Karaoke.Dance;

namespace Singularity.Services.Karaoke.Dance;

public enum CheckResult { Good, Problem, Busy, Unknown }

/// <summary>One line of the Kinect check: what was looked at, what was found, and what to do about it.</summary>
/// <param name="Link">A page that helps, or <see cref="KinectCheckup.SoundSettings"/>; opened by a button.</param>
public sealed record KinectCheck(string Name, CheckResult Result, string Found, string? Fix = null, string? Link = null);

/// <summary>Turns what Windows and the running sensor say into a list a person can follow from top to bottom.</summary>
public static class KinectCheckup
{
    /// <summary>Microsoft's page for the runtime with the driver, version 2.2.1811.</summary>
    public const string RuntimePage = "https://www.microsoft.com/en-us/download/details.aspx?id=57578";

    /// <summary>Not a page: Windows' own window with the recording devices.</summary>
    public const string SoundSettings = "sound";

    /// <summary>The sensor sends 30 frames a second, or 15 in a dark room.</summary>
    public const double SlowFps = 14;

    /// <param name="dropouts">How often the sensor stopped sending during the check.</param>
    public static IReadOnlyList<KinectCheck> Evaluate(KinectFacts facts, BodySourceState sensor, double fps, int people, int dropouts = 0)
    {
        if (!facts.IsWindows)
            return new[] { new KinectCheck("Kinect software", CheckResult.Problem, "The Kinect only works on Windows.") };
        const CheckResult good = CheckResult.Good, problem = CheckResult.Problem, unknown = CheckResult.Unknown;
        bool watching = sensor == BodySourceState.Watching;

        var software = facts.RuntimeVersion is null
            ? new KinectCheck("Kinect software", problem, "Microsoft's Kinect software isn't installed.",
                "Unplug the Kinect, install the Kinect for Windows Runtime 2.2 from Microsoft, then plug the Kinect in again.", RuntimePage)
            : !facts.ServiceRuns && !watching
                ? new KinectCheck("Kinect software", problem, $"Version {facts.RuntimeVersion} is installed, but its service \"Kinect Monitor\" isn't running.",
                    "Restart the PC. If that doesn't help, install the Kinect software again.", RuntimePage)
                : new KinectCheck("Kinect software", good, $"Version {facts.RuntimeVersion} is installed and running.");

        var connection = facts.Connected
            ? new KinectCheck("Connection", good, "Windows sees the Kinect.")
            : new KinectCheck("Connection", problem, "Windows doesn't see a Kinect.",
                "Check that its power supply is in a wall socket and lit, and that the cable is in a USB 3 port of the PC itself, not a hub.");

        var usb = !facts.Connected ? new KinectCheck("USB port", unknown, "Checked once the Kinect is connected.")
            : facts.Usb3 switch
            {
                true => new KinectCheck("USB port", good, "Running at USB 3 speed."),
                false => new KinectCheck("USB port", problem, "Running slower than USB 3, which is too slow for the Kinect.",
                    "Move the cable to a USB 3 port of the PC itself (often blue inside, or marked SS), without a hub or extension cable."),
                null => new KinectCheck("USB port", unknown, "Windows doesn't say how fast this port is. The Kinect needs USB 3."),
            };

        var driver = !facts.Connected ? new KinectCheck("Driver", unknown, "Checked once the Kinect is connected.")
            : facts.DriverWorks ? new KinectCheck("Driver", good, facts.DriverVersion is { } v ? $"Working, version {v}." : "Working.")
            : new KinectCheck("Driver", problem, facts.DriverProblem > 0 ? $"Windows reports a problem with the driver (code {facts.DriverProblem})." : "Windows has no Kinect driver for it.",
                facts.RuntimeVersion is null ? "The Kinect software above brings the driver." : "Unplug the Kinect, wait ten seconds and plug it in again. If that doesn't help, install the Kinect software again.",
                facts.RuntimeVersion is null ? null : RuntimePage);

        var tracking = sensor switch
        {
            // Windows' effects on the Kinect's microphone make the whole sensor restart, over and over (seen 2026-12-31: 8 s on, 5 s off).
            BodySourceState.Watching or BodySourceState.Starting when dropouts > 0 => new KinectCheck("Seeing people", problem,
                $"It works, but stopped {(dropouts == 1 ? "once" : $"{dropouts} times")} since the check began.",
                "This is usually caused by Windows' audio enhancements on the Kinect's microphone. Open the recording devices, double-click \"Microphone Array (Xbox NUI Sensor)\", "
                + "and on the Advanced tab untick \"Enable audio enhancements\". Then run this check again for half a minute. If it still stops, try another USB 3 port.", SoundSettings),
            BodySourceState.Watching when fps is > 0 and < SlowFps => new KinectCheck("Seeing people", problem, $"Only {fps:0} pictures a second arrive; it should be 30.",
                "Turn on more light, close other programs that use the Kinect or a lot of the PC, or try another USB 3 port."),
            BodySourceState.Watching => new KinectCheck("Seeing people", good, (fps > 0 ? $"Working, {fps:0} times a second. " : "Working. ") + people switch
            {
                0 => "Nobody in view: stand 2 to 4 metres in front of it.",
                1 => "1 person in view.",
                _ => $"{people} people in view.",
            }),
            BodySourceState.Starting => new KinectCheck("Seeing people", CheckResult.Busy, "Starting the Kinect; this takes up to 15 seconds…"),
            BodySourceState.Off => new KinectCheck("Seeing people", unknown, "Not tried yet."),
            _ => new KinectCheck("Seeing people", problem, "The Kinect doesn't start.",
                Fixable(software, connection, usb, driver) ? "Solve what is marked above first." : "Close other programs that use the Kinect, unplug its power for ten seconds and check again. If it still doesn't start, restart the PC."),
        };
        return new[] { software, connection, usb, driver, tracking };
    }

    private static bool Fixable(params KinectCheck[] checks)
    {
        foreach (var c in checks) if (c.Result == CheckResult.Problem) return true;
        return false;
    }
}
