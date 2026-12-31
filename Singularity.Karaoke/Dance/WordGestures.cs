using System.Text;
using Singularity.Contracts.UltraStar;

namespace Singularity.Karaoke.Dance;

/// <summary>A sung word with its gesture.</summary>
public sealed record WordGesture(double TimeMs, string Word, DancePose Pose);

/// <summary>
/// Words that a dancer can show, in the languages people here sing in (English, Dutch, some German, French and Spanish).
/// Only the upper body: the feet keep doing the move.
/// </summary>
public static class WordGestures
{
    private static readonly (DancePose Pose, string Words)[] Table =
    {
        // Hands meet over the head, elbows out: a big heart.
        (new(125, 215, 125, 215), "love heart hearts loving liefde hart houden liebe herz amour coeur amor corazon"),
        (new(140, 150, 140, 150), "hands air high higher up sky heaven handen lucht hoog omhoog hemel hoch himmel ciel cielo arriba"),
        // One arm out to the room.
        (new(50, -45, 95, 95, Torso: 5), "you your yours jou jij jouw dich dir du toi tu ti"),
        // Both hands on the chest.
        (new(40, -115, 40, -115), "me my mine mij mijn ik mich mein moi mi soul ziel alma"),
        (new(100, 105, 100, 105), "fly flying wings bird free vliegen vleugels vogel vrij fliegen frei voler libre volar"),
        (new(20, -35, 20, -35, Torso: 0), "down low fall falling ground beneden vallen unten fallen abajo"),
        (new(165, 200, 165, 200), "clap klap applaus"),
        (new(50, -45, 150, 175), "star stars sun moon light shine ster sterren zon maan licht stern sonne soleil lune sol luna"),
        (new(50, -45, 70, 195, Torso: 6), "call phone telephone talk listen hear bel telefoon luister hoor"),
        (new(80, -160, 80, -160), "cry tears think mind head huilen tranen denk hoofd"),
        (new(15, 10, 90, 180), "stop wait no never nee nooit wacht nein nie non"),
        (new(50, -45, 85, 200, Torso: 10), "see look eyes watch zie kijk ogen augen yeux ojos"),
        (new(85, 175, 85, 175), "strong fight power sterk vecht kracht stark"),
        (new(140, 125, 140, 190, Torso: 8), "wave goodbye bye zwaai dag tschuss adios"),
    };

    private static readonly Dictionary<string, DancePose> ByWord =
        Table.SelectMany(t => t.Words.Split(' ').Select(w => (w, t.Pose))).GroupBy(p => p.w).ToDictionary(g => g.Key, g => g.First().Pose);

    /// <summary>Every word of the song that has a gesture, at the moment it is sung. Words sung all the time (a chorus of
    /// "me, me, me") would drown the moves; <see cref="DanceRoutine"/> leaves a move between two gestures.</summary>
    public static IReadOnlyList<WordGesture> In(UltraStarSong song)
    {
        var found = new List<WordGesture>();
        var word = new StringBuilder();
        double from = 0;
        void End()
        {
            string w = word.ToString();
            word.Clear();
            if (ByWord.TryGetValue(w, out var pose)) found.Add(new WordGesture(from, w, pose));
        }
        foreach (var voice in song.Voices)
        {
            foreach (var n in voice.Notes)
            {
                // A space (before or after a syllable) or a new line ends the word; "~" carries one on.
                if (n.Type == NoteType.LineBreak || n.Syllable.StartsWith(' ')) End();
                if (n.Type == NoteType.LineBreak) continue;
                foreach (char c in n.Syllable.Normalize(NormalizationForm.FormD))
                {
                    if (char.IsLetter(c))
                    {
                        if (word.Length == 0) from = song.BeatToMs(n.StartBeat);
                        word.Append(char.ToLowerInvariant(c));
                    }
                    else if (c is ' ' or '-' or '\'' or '’') End();
                }
            }
            End();
        }
        return found.OrderBy(g => g.TimeMs).ToList();
    }
}
