using System;
using System.Collections.Generic;
using System.Linq;
using Singularity.Services.Karaoke.Dance;

namespace Singularity.Services.Setup;

public enum SetupPart { Microphones, Ai, Graphics, Videos, Kinect }

/// <summary>Optional: not there, and singing doesn't miss it.</summary>
public enum SetupState { Ready, Missing, Optional }

/// <summary>One line of the setup page: what was looked at, what was found, and what can be done about it.</summary>
/// <param name="Install">What the install button says; null when there is nothing to install.</param>
/// <param name="Bytes">What installing downloads.</param>
/// <param name="LinkText">A button that opens <paramref name="Link"/>: a web page, a Windows settings page, or "page:" and a page of the app.</param>
public sealed record SetupCheck(SetupPart Part, string Name, SetupState State, string Found, string? Install = null, long Bytes = 0, string? LinkText = null, string? Link = null);

/// <summary>Turns what the PC has into the lines of the setup page.</summary>
public static class SetupCheckup
{
    public static IReadOnlyList<SetupCheck> Evaluate(SetupFacts f) => new[] { Microphones(f), Ai(f), Graphics(f), Videos(f), Kinect(f) };

    private static SetupCheck Microphones(SetupFacts f)
    {
        const string name = "Microphones";
        if (f.MicrophonesBlocked)
            return new(SetupPart.Microphones, name, SetupState.Missing, "Windows doesn't let apps use the microphone. Switch on microphone access for desktop apps.",
                LinkText: "Open Windows settings", Link: "ms-settings:privacy-microphone");
        return f.Microphones switch
        {
            null => new(SetupPart.Microphones, name, SetupState.Optional, "Couldn't be checked on this PC.", LinkText: "Set up microphones", Link: "page:MicSetup"),
            { Count: 0 } => new(SetupPart.Microphones, name, SetupState.Missing, "None found. Plug one in and it shows up here.", LinkText: "Open Windows settings", Link: "ms-settings:sound"),
            var mics => new(SetupPart.Microphones, name, SetupState.Ready, $"{mics.Count} found: {string.Join(", ", mics)}.", LinkText: "Set up microphones", Link: "page:MicSetup"),
        };
    }

    private static SetupCheck Ai(SetupFacts f)
    {
        const string name = "AI charts and vocal removal";
        if (f.EngineInstalled && f.MissingModels.Count == 0)
            return new(SetupPart.Ai, name, SetupState.Ready, "Installed. New songs get notes and lyrics, and their vocals removed.");
        if (!f.AiSource && !f.EngineInstalled)
            return new(SetupPart.Ai, name, SetupState.Missing, "Its files are missing from this copy of Singularity. Install Singularity again to get them.");
        var plan = AiPlan.For(f);
        return new(SetupPart.Ai, name, SetupState.Missing, f.EngineInstalled
                ? $"Installed, but {(f.MissingModels.Count == 1 ? "a model is" : $"{f.MissingModels.Count} models are")} missing: the AI that {string.Join(", and the one that ", f.MissingModels.Select(m => m.Does))}."
                : "Not installed. Without it, only songs that already have a chart can be sung, with the original vocals.",
            f.EngineInstalled ? "Download" : "Install", plan.DownloadBytes);
    }

    private static SetupCheck Graphics(SetupFacts f)
    {
        const string name = "Graphics card";
        string card = f.GraphicsCards.FirstOrDefault(SetupFacts.IsNvidia) ?? (f.NvidiaDriver ? "NVIDIA card" : "");
        if (f.NvidiaDriver)
        {
            if (f is { EngineInstalled: true, EngineProcessorOnly: true })
                return f.MissingModels.Count > 0
                    ? new(SetupPart.Graphics, name, SetupState.Missing, $"{card}, not used by the AI yet. The download above fixes that.")
                    : new(SetupPart.Graphics, name, SetupState.Missing, $"{card}, but the installed AI doesn't use it, so each new song takes minutes longer.", "Use it", AiPlan.For(f).DownloadBytes);
            return new(SetupPart.Graphics, name, SetupState.Ready, f.EngineInstalled ? $"{card}. The AI uses it." : $"{card}. The AI will use it.");
        }
        if (card.Length > 0)
            return new(SetupPart.Graphics, name, SetupState.Missing, $"{card}, but its driver doesn't work or is too old.", LinkText: "Open NVIDIA's driver page", Link: "https://www.nvidia.com/drivers");
        return new(SetupPart.Graphics, name, SetupState.Optional,
            (f.GraphicsCards.Count > 0 ? f.GraphicsCards[0] + ". " : "") + "The AI needs an NVIDIA card to be fast. Without one everything works, but each new song takes minutes longer.");
    }

    private static SetupCheck Videos(SetupFacts f)
    {
        const string name = "Music videos";
        bool youTube = !f.YtDlp || !f.JavaScript;
        if (f.Ffmpeg && !youTube) return new(SetupPart.Videos, name, SetupState.Ready, "Installed. New songs get their music video from YouTube.");
        return new(SetupPart.Videos, name, SetupState.Missing,
            !f.Ffmpeg ? "FFmpeg is missing. It plays videos, and new songs can't be made without it."
            : !f.YtDlp ? "The YouTube tool is missing, so new songs show their cover instead of a video."
            : "The YouTube tool lacks Deno, which YouTube now requires. Many videos won't be found.",
            "Install", MediaTools.BytesFor(!f.Ffmpeg, youTube));
    }

    private static SetupCheck Kinect(SetupFacts f)
    {
        const string name = "Kinect for dancers";
        var k = f.Kinect;
        if (!k.IsWindows) return new(SetupPart.Kinect, name, SetupState.Optional, "Only works on Windows.");
        if (k.RuntimeVersion is null && f.KinectDriver)
            return new(SetupPart.Kinect, name, k.Connected ? SetupState.Missing : SetupState.Optional, k.Connected
                    ? "Windows is setting up the Kinect. If this stays, unplug it, wait ten seconds and plug it in again."
                    : "Its software is ready. Plug the Kinect into a USB 3 port and Windows does the rest.",
                LinkText: "Check the Kinect", Link: "page:MicSetup");
        if (k.RuntimeVersion is null)
            return new(SetupPart.Kinect, name, k.Connected ? SetupState.Missing : SetupState.Optional, k.Connected
                    ? "Connected, but Microsoft's Kinect software is missing. Unplug the Kinect, install the software, then plug it in again."
                    : "Optional. With a Kinect V2, friends can dance behind the singer for extra points. Install its software before you plug it in.",
                "Install", KinectInstaller.Bytes, "Microsoft's page", KinectCheckup.RuntimePage);
        return k is { Connected: true, DriverWorks: true } and not { Usb3: false }
            ? new(SetupPart.Kinect, name, SetupState.Ready, "Connected and ready.", LinkText: "Test it", Link: "page:MicSetup")
            : new(SetupPart.Kinect, name, k.Connected ? SetupState.Missing : SetupState.Optional,
                k.Connected ? "Connected, but something isn't right yet. The Kinect check says what to do." : "The software is installed, but no Kinect is connected.",
                LinkText: "Check the Kinect", Link: "page:MicSetup");
    }
}
