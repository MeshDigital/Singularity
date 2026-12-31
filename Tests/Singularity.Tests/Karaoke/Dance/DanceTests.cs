using System.Numerics;
using Xunit;
using Singularity.Contracts.UltraStar;
using Singularity.Karaoke.Dance;

namespace Singularity.Tests.Karaoke.Dance;

public class DanceTests
{
    // ── Beats ──────────────────────────────────────────────────────────────

    /// <summary>Drum hits on noise: a kick every beat, a hi-hat halfway, optionally speeding up.</summary>
    private static float[] Drums(double bpm, double seconds, double offsetMs, double drift = 0, int rate = 16000)
    {
        var audio = new float[(int)(seconds * rate)];
        var random = new Random(3);
        for (int i = 0; i < audio.Length; i++) audio[i] = (float)(random.NextDouble() - 0.5) * 0.01f;
        double t = offsetMs / 1000, period = 60 / bpm;
        while (t < seconds)
        {
            Hit(t, 0.8);
            Hit(t + period / 2, 0.2);
            t += period;
            period *= 1 - drift;
        }
        return audio;

        void Hit(double at, double gain)
        {
            int from = (int)(at * rate);
            for (int i = 0; i < rate / 20 && from + i < audio.Length; i++)
                audio[from + i] += (float)(gain * Math.Exp(-i / (rate * 0.012)) * (random.NextDouble() * 2 - 1));
        }
    }

    [Theory]
    [InlineData(120, 240)] // the chart's grid is twice the tempo
    [InlineData(128, 300)] // the chart's BPM has nothing to do with it
    [InlineData(96, 384)]
    public void Beats_FollowTheDrums_WhateverTheChartsGrid(double bpm, double chartBpm)
    {
        const double offset = 230;
        var beats = BeatTracker.Track(Drums(bpm, 40, offset), 16000, chartBpm);
        double period = 60_000 / bpm;
        var inside = beats.Where(b => b is > 2000 and < 38_000).ToList();
        Assert.InRange(inside.Count, 36_000 / period - 2, 36_000 / period + 2);
        Assert.All(inside, b =>
        {
            double off = (b - offset) % period;
            Assert.True(Math.Min(off, period - off) < 35, $"{b} is {off:0} ms after a beat");
        });
    }

    [Fact]
    public void Beats_FollowABandThatSpeedsUp()
    {
        const double drift = 0.0005; // 110 to about 114 a minute over 40 s
        var beats = BeatTracker.Track(Drums(110, 40, 100, drift), 16000, 110);
        double t = 100, period = 60_000.0 / 110;
        var real = new List<double>();
        while (t < 40_000) { real.Add(t); t += period; period *= 1 - drift; }
        Assert.All(beats.Where(b => b is > 2000 and < 38_000), b => Assert.True(real.Min(r => Math.Abs(r - b)) < 40));
    }

    [Fact]
    public void Silence_HasNoBeats() => Assert.Empty(BeatTracker.Track(new float[16000 * 20], 16000, 120));

    [Theory]
    [InlineData(300, 150)]
    [InlineData(60, 120)]
    [InlineData(0, 120)]
    public void ChartTempo_FoldsIntoADanceableOne(double bpm, double expected) => Assert.Equal(expected, BeatTracker.FoldBpm(bpm));

    // ── Routine ────────────────────────────────────────────────────────────

    private static UltraStarSong Song(string title = "Song")
    {
        // 120 a minute, a line every eight counts (32 chart beats); lines 2 and 6 have the same words.
        var notes = new List<UltraStarNote>();
        for (int line = 0; line < 10; line++)
        {
            string word = line is 2 or 6 ? "everybody dance tonight" : $"line number {(char)('a' + line)} of the verse";
            int at = line * 32;
            foreach (var w in word.Split(' ')) { notes.Add(new(NoteType.Regular, at, 3, 60, " " + w)); at += 4; }
            notes.Add(UltraStarNote.LineBreak(at));
        }
        return new UltraStarSong { Title = title, Artist = "Artist", Bpm = 120, GapMs = 1000, AudioFile = "a.mp3", Voices = new[] { new UltraStarVoice(notes) } };
    }

    private static double[] Beats() => Enumerable.Range(0, 100).Select(i => i * 500.0).ToArray();

    [Fact]
    public void Routine_IsTheSameEveryTime_AndDiffersBetweenSongs()
    {
        string Moves(UltraStarSong s) => string.Join(",", DanceRoutine.Create(s, Beats()).Hits.Select(h => h.Move));
        Assert.Equal(Moves(Song()), Moves(Song()));
        Assert.NotEqual(Moves(Song()), Moves(Song("Another")));
    }

    [Fact]
    public void Routine_StartsItsEightsOnTheLines_AndRepeatsTheMoveForTheSameWords()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        Assert.Equal(1000, routine.Hits[0].TimeMs); // the first line
        List<DancePose> Block(int i) => routine.Hits.Where(h => h.TimeMs >= 1000 + i * 4000 - 1 && h.TimeMs < 1000 + (i + 1) * 4000 - 1).Select(h => h.Pose).ToList();
        Assert.Equal(Block(2), Block(6));
    }

    [Fact]
    public void SungWords_AreActedOut_OnTheBeatTheyAreSungOn_AndNeverTwiceInARow()
    {
        var notes = new List<UltraStarNote>();
        for (int line = 0; line < 8; line++)
        {
            int at = line * 32;
            foreach (var s in new[] { "Come", " fly", "~", "ing", " with", " me", " my", " heart" }) { notes.Add(new(NoteType.Regular, at, 3, 60, s)); at += 4; }
            notes.Add(UltraStarNote.LineBreak(at - 1));
        }
        var song = new UltraStarSong { Title = "T", Artist = "A", Bpm = 120, GapMs = 1000, AudioFile = "a.mp3", Voices = new[] { new UltraStarVoice(notes) } };
        Assert.Equal(new[] { "flying", "me", "my", "heart" }, WordGestures.In(song).Take(4).Select(g => g.Word));
        var hits = DanceRoutine.Create(song, Beats()).Hits;
        Assert.Contains(hits, h => h.Word == "flying");
        Assert.All(hits.Zip(hits.Skip(1)), p => Assert.False(p.First.Word.Length > 0 && p.Second.Word.Length > 0));
        Assert.All(hits.Where(h => h.Word.Length > 0), h => Assert.Contains(WordGestures.In(song), g => g.Word == h.Word && Math.Abs(g.TimeMs - h.TimeMs) <= 501));
    }

    [Fact]
    public void ALongSong_UsesManyMoves_AndKeepsTheChorusApart()
    {
        var notes = new List<UltraStarNote>();
        for (int line = 0; line < 32; line++)
        {
            int at = line * 32;
            string text = line % 8 >= 6 ? "everybody dance tonight" : $"verse {(char)('a' + line)} goes over there";
            foreach (var w in text.Split(' ')) { notes.Add(new(NoteType.Regular, at, 3, 60, " " + w)); at += 4; }
            notes.Add(UltraStarNote.LineBreak(at));
        }
        foreach (var title in new[] { "One", "Two", "Three" })
        {
            var song = new UltraStarSong { Title = title, Artist = "A", Bpm = 120, GapMs = 1000, AudioFile = "a.mp3", Voices = new[] { new UltraStarVoice(notes) } };
            var blocks = DanceRoutine.Create(song, Enumerable.Range(0, 300).Select(i => i * 500.0).ToArray(), ms => ms % 7000).Hits.GroupBy(h => (int)((h.TimeMs - 1000) / 4000)).ToList();
            string Name(int block) => blocks.First(b => b.Key == block).First().Move.Replace(" (other side)", "");
            Assert.True(Enumerable.Range(0, 32).Select(Name).Distinct().Count() >= 9);
            Assert.All(new[] { 14, 22, 30 }, b => Assert.Equal(Name(6), Name(b)));
            Assert.DoesNotContain(Name(6), Enumerable.Range(8, 6).Select(Name));
        }
    }

    [Fact]
    public void Coach_IsInThePoseOnTheBeat()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        Assert.All(routine.Hits, h =>
        {
            var pose = routine.At(h.TimeMs);
            for (int l = 0; l < DancePose.LimbCount; l++) Assert.InRange(DancePose.AngleBetween(pose, h.Pose, (Limb)l), 0, 0.2);
        });
    }

    [Fact]
    public void EveryMove_HasPosesInOrder_ThatAreWorthMovingFor() => Assert.All(DanceMoves.All, m =>
    {
        Assert.Equal(m.Hits.Select(h => h.Count).Distinct().OrderBy(c => c), m.Hits.Select(h => h.Count));
        Assert.InRange(m.Hits[^1].Count, 0, DanceMove.Counts - 1);
        for (int i = 1; i < m.Hits.Count; i++)
            Assert.True(Enumerable.Range(0, 4).Max(l => DancePose.AngleBetween(m.Hits[i - 1].Pose, m.Hits[i].Pose, (Limb)l)) > 40, $"{m.Name}, pose {i}");
    });

    // ── Scoring ────────────────────────────────────────────────────────────

    /// <summary>Dances a whole routine; returns the bonus the dancers earn their singer.</summary>
    private static int Bonus(DanceRoutine routine, Func<double, DancePose> dancer, int places = 1, double wobble = 0, Action<Body>? spoil = null)
    {
        var lineup = new DancerLineup(new[] { 1 }, places);
        var random = new Random(5);
        double at = 0;
        for (; at < 1000; at += 33) lineup.Update(new[] { DemoBodySource.BodyIn(new DancePose(170, 175, 170, 175), 7) }, at);
        Assert.Single(lineup.Slots, s => s.IsTaken);
        double end = routine.EndMs + 1000;
        var session = new DanceSession(routine, lineup, 0, end);
        for (double ms = 0; ms < end; ms += 33.3)
        {
            var body = DemoBodySource.BodyIn(dancer(ms), 7, random: random, wobble: wobble);
            spoil?.Invoke(body);
            lineup.Update(new[] { body }, at + ms);
            session.Add(new[] { body }, ms + DanceSession.SensorDelayMs);
        }
        session.Advance(end + 1000);
        return session.BonusOf(1);
    }

    [Fact]
    public void DancingOnPoint_EarnsNearlyTheWholeBonus_AndRoughlyStillMost()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        Assert.InRange(Bonus(routine, routine.At), 970, 1000);
        Assert.InRange(Bonus(routine, routine.At, wobble: 25), 800, 1000);
    }

    [Fact]
    public void DancingLate_EarnsLess_AndMuchTooLateAlmostNothing()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        int onTime = Bonus(routine, routine.At), late = Bonus(routine, ms => routine.At(ms - 330)), wrong = Bonus(routine, ms => routine.At(ms - 700));
        Assert.True(late < onTime - 80, $"{late} against {onTime}");
        Assert.True(wrong < 500 && wrong < late, $"{wrong} against {late}");
    }

    [Fact]
    public void StandingStill_EarnsNextToNothing_InAnyPose()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        foreach (var pose in new[] { DancePose.Rest, new DancePose(90, 90, 90, 90), new DancePose(150, 160, 150, 160) })
            Assert.InRange(Bonus(routine, _ => pose), 0, 60);
    }

    [Fact]
    public void AnotherSongsRoutine_EarnsLittle()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        foreach (var title in new[] { "Another", "Third", "Fourth" })
        {
            var other = DanceRoutine.Create(Song(title), Beats());
            Assert.InRange(Bonus(routine, other.At), 0, 550);
        }
    }

    [Fact]
    public void HiddenLegs_CostNothing()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        int bonus = Bonus(routine, routine.At, spoil: b =>
        {
            foreach (var j in new[] { BodyJoint.KneeLeft, BodyJoint.KneeRight, BodyJoint.AnkleLeft, BodyJoint.AnkleRight })
                (b.Joints[(int)j], b.Tracking[(int)j]) = (default, JointTracking.None);
        });
        Assert.InRange(bonus, 970, 1000);
    }

    [Fact]
    public void AnEmptyPlace_EarnsNothing()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        Assert.InRange(Bonus(routine, routine.At, places: 2), 480, 500);
    }

    [Fact]
    public void GoldMoves_AreFew_FarApart_AndWorthMore()
    {
        var routine = DanceRoutine.Create(Song(), Beats());
        var gold = routine.Hits.Where(h => h.IsGold).ToList();
        Assert.InRange(gold.Count, 1, 4);
        Assert.All(gold.Zip(gold.Skip(1)), p => Assert.True(p.Second.TimeMs - p.First.TimeMs >= 25_000));
        // Standing still at one gold move costs more than at one other pose.
        int Skipping(DanceHit hit) => Bonus(routine, ms => Math.Abs(ms - hit.TimeMs) < 900 ? DancePose.Rest : routine.At(ms));
        Assert.True(Skipping(gold[0]) < Skipping(routine.Hits.Last(h => !h.IsGold)) - 15);
    }

    // ── Someone's own dance ────────────────────────────────────────────────

    private static DanceRecording Record(DanceRoutine danced, double from, double to)
    {
        var recorder = new DanceRecorder();
        for (double ms = from; ms < to; ms += 33.3) recorder.Add(ms, DemoBodySource.BodyIn(danced.At(ms), 1));
        return recorder.Finish()!;
    }

    [Fact]
    public void ARecordedDance_BecomesTheRoutine_WhereItWasDanced()
    {
        var made = DanceRoutine.Create(Song(), Beats());
        var danced = DanceRoutine.Create(Song("Another"), Beats());
        var recording = DanceRecording.FromJson(Record(danced, 5000, 30_000).ToJson(Song()))!;
        var routine = made.With(recording);
        Assert.True(routine.IsRecorded);
        foreach (double ms in new[] { 9000.0, 15_500, 24_000 })
            for (int l = 0; l < 4; l++) Assert.InRange(DancePose.AngleBetween(routine.At(ms), danced.At(ms), (Limb)l), 0, 25);
        Assert.Equal(made.Hits.Where(h => h.TimeMs > 31_000).Select(h => h.Pose), routine.Hits.Where(h => h.TimeMs > 31_000).Select(h => h.Pose));
        Assert.InRange(Bonus(routine, routine.At), 900, 1000);
        Assert.InRange(Bonus(routine, _ => DancePose.Rest), 0, 60);
    }

    [Fact]
    public void ATooShortRecording_OrABrokenFile_IsNothing()
    {
        var recorder = new DanceRecorder();
        for (double ms = 0; ms < 5000; ms += 33) recorder.Add(ms, DemoBodySource.BodyIn(DancePose.Rest, 1));
        Assert.Null(recorder.Finish());
        Assert.Null(DanceRecording.FromJson("{}"));
        Assert.Null(DanceRecording.FromJson("not json"));
    }

    // ── Line-up ────────────────────────────────────────────────────────────

    private static readonly DancePose Up = new(170, 175, 170, 175);
    private static Body Person(ulong id, float x, bool up = false) => DemoBodySource.BodyIn(up ? Up : DancePose.Rest, id, x);

    private static void Hold(DancerLineup lineup, double from, double to, params Body[] bodies)
    {
        for (double t = from; t <= to; t += 33) lineup.Update(bodies, t);
    }

    [Theory]
    [InlineData(1, true, 3)]
    [InlineData(2, true, 2)]
    [InlineData(3, true, 1)]
    [InlineData(1, false, 3)]
    [InlineData(2, false, 3)]
    [InlineData(3, false, 2)]
    public void Limit_KeepsEveryoneWithinTheSensorsSix(int singers, bool inView, int expected) => Assert.Equal(expected, DancerLineup.Limit(singers, inView));

    [Fact]
    public void OnlyPeopleWhoHoldTheirHandsUp_Dance()
    {
        var lineup = new DancerLineup(new[] { 1 }, 2);
        Hold(lineup, 0, 3000, Person(1, -0.5f), Person(2, 0.5f, up: true));
        Assert.Equal(2ul, Assert.Single(lineup.Slots, s => s.IsTaken).BodyId);
        Hold(lineup, 3033, 3300, Person(1, -0.5f, up: true), Person(2, 0.5f)); // too short
        Assert.Single(lineup.Slots, s => s.IsTaken);
    }

    [Fact]
    public void Dancers_JoinTheSingerOnTheirSide_OrTheOneWithRoom()
    {
        var lineup = new DancerLineup(new[] { 1, 2 }, 1);
        Hold(lineup, 0, 1000, Person(5, 1f, up: true));
        Assert.Equal(5ul, lineup.Slots.Single(s => s.Lead == 2).BodyId);
        Hold(lineup, 1033, 2100, Person(5, 1f), Person(6, 1.3f, up: true)); // player 2 is full
        Assert.Equal(6ul, lineup.Slots.Single(s => s.Lead == 1).BodyId);
    }

    [Fact]
    public void ALostDancer_KeepsTheirPlaceForAMoment()
    {
        var lineup = new DancerLineup(new[] { 1 }, 1);
        Hold(lineup, 0, 1000, Person(5, 0, up: true));
        Hold(lineup, 1033, 2500);
        Hold(lineup, 2533, 2600, Person(9, 1.4f), Person(8, 0.2f)); // back under a new number; 9 is someone else
        Assert.Equal(8ul, lineup.Slots[0].BodyId);
        Hold(lineup, 2633, 8000, Person(9, 1.4f));
        Assert.False(lineup.Slots[0].IsTaken);
    }

    [Fact]
    public void WhenTheSensorItselfStopsForAMoment_DancersKeepTheirPlace()
    {
        var lineup = new DancerLineup(new[] { 1 }, 1);
        Hold(lineup, 0, 1000, Person(5, 0, up: true));
        Hold(lineup, 7000, 7100, Person(8, 0.1f)); // six seconds without a single frame, then new numbers
        Assert.Equal(8ul, lineup.Slots[0].BodyId);
    }

    [Fact]
    public void ABodyWithHandsAtRest_IsNotRaisingThem()
    {
        Assert.False(Person(1, 0).HandsUp);
        Assert.True(Person(1, 0, up: true).HandsUp);
        Assert.Equal(new Vector3(0.4f, 0.25f, 2.5f), Person(1, 0.4f).Position);
    }

    // ── Singers ────────────────────────────────────────────────────────────

    /// <summary>Someone with a microphone in their right hand, a little under and in front of the mouth.</summary>
    private static Body WithMic(ulong id, float x, bool lowered = false)
    {
        var body = Person(id, x);
        if (lowered) return body;
        body.Joints[(int)BodyJoint.HandRight] = body[BodyJoint.Head] + new Vector3(0.04f, -0.20f, -0.15f);
        return body;
    }

    private static PersonRole RoleOf(DancerLineup lineup, SingerSpotter spotter, ulong id) =>
        lineup.Slots.Any(s => s.BodyId == id) ? PersonRole.Dancer : spotter.IsSinger(id) ? PersonRole.Singer : PersonRole.None;

    [Fact]
    public void SingersAtBothSides_AreRecognised_AndArentDancers()
    {
        var spotter = new SingerSpotter();
        var lineup = new DancerLineup(new[] { 1, 2 }, 1, spotter);
        Hold(lineup, 0, 2000, WithMic(1, -1.4f), Person(2, 0), WithMic(3, 1.4f));
        Assert.Equal((PersonRole.Singer, PersonRole.None, PersonRole.Singer), (RoleOf(lineup, spotter, 1), RoleOf(lineup, spotter, 2), RoleOf(lineup, spotter, 3)));
        Hold(lineup, 2033, 4500, Person(1, -1.4f, up: true), Person(2, 0, up: true), WithMic(3, 1.4f, lowered: true)); // arms up in the chorus
        Assert.Equal((PersonRole.Singer, PersonRole.Dancer, PersonRole.Singer), (RoleOf(lineup, spotter, 1), RoleOf(lineup, spotter, 2), RoleOf(lineup, spotter, 3)));
    }

    [Fact]
    public void ASingerTheSensorLoses_IsStillASinger()
    {
        var spotter = new SingerSpotter();
        Assert.False(spotter.IsSinger(1));
        for (double t = 0; t < 3000; t += 33) spotter.Update(new[] { WithMic(1, 1) }, t);
        for (double t = 3000; t < 12_000; t += 33) spotter.Update(Array.Empty<Body>(), t);
        spotter.Update(new[] { Person(8, 1.2f), Person(9, -1) }, 12_000);
        Assert.True(spotter.IsSinger(8));
        Assert.False(spotter.IsSinger(9));
    }

    [Fact]
    public void ADancerWhoTurnsOutToSing_LosesThePlace_AndTheOtherWayRound()
    {
        var spotter = new SingerSpotter();
        var lineup = new DancerLineup(new[] { 1 }, 1, spotter);
        Hold(lineup, 0, 1000, Person(1, 0, up: true));
        Assert.Equal(PersonRole.Dancer, RoleOf(lineup, spotter, 1));
        Hold(lineup, 1033, 6000, WithMic(1, 0));
        Assert.Equal(PersonRole.Singer, RoleOf(lineup, spotter, 1));
        Hold(lineup, 6033, 10_200, Person(1, 0, up: true));
        Assert.Equal(PersonRole.Dancer, RoleOf(lineup, spotter, 1));
    }

    [Fact]
    public void ARoleSetByHand_IsKept()
    {
        var spotter = new SingerSpotter();
        var lineup = new DancerLineup(new[] { 1 }, 2, spotter);
        Hold(lineup, 0, 100, Person(1, -1), Person(2, 1));
        spotter.Set(1, true);
        spotter.Set(2, false);
        Hold(lineup, 133, 6000, Person(1, -1, up: true), WithMic(2, 1));
        Assert.Equal((PersonRole.Singer, PersonRole.None), (RoleOf(lineup, spotter, 1), RoleOf(lineup, spotter, 2)));
    }

    [Fact]
    public void NobodyIsTakenForASinger_ByDancingAnyOfTheMoves()
    {
        var mistaken = new List<string>();
        foreach (var move in DanceMoves.All)
        {
            var spotter = new SingerSpotter();
            for (double t = 0; t < 16_000; t += 33) // on a slow song's beat, twice as long as a move is ever repeated
            {
                double count = t / 700 % DanceMove.Counts;
                spotter.Update(new[] { DemoBodySource.BodyIn(move.Hits.Last(h => h.Count <= count || h == move.Hits[0]).Pose, 1) }, t);
            }
            if (spotter.IsSinger(1)) mistaken.Add(move.Name);
        }
        Assert.Empty(mistaken);
    }
}
