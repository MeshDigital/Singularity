# Singularity user guide

This guide covers setting Singularity up, filling it with songs, and running a karaoke night. It's written for the
person at the laptop; the people singing only need a microphone.

## 1. First start

Start Singularity. The menu on the left has three groups:

- At the top: Sing (song select), Add songs, Microphone
- **Get music**: Search (find a single file on Soulseek by hand) and Downloads
- **System**: Dashboard, Library, Users and Settings, mostly inherited from ORBIT

The first time Singularity starts, **Get ready to sing** shows what your PC has: microphones, the AI part, a graphics
card for it, the music video tools and a Kinect. **Install everything** fetches what is missing, with its size and
progress; the Kinect's software has its own button. You can skip the page, or sing while it installs. An install that was
stopped carries on when you start it again. The page is in Settings → System → **Check and install…** afterwards.

Then open **Settings** and work through the cards from the top.

### Accounts

| Account | What it's for | Without it |
|---|---|---|
| **Soulseek** | Downloading songs | You can only use songs you already have, or audio files on your PC |
| **Spotify** (optional) | Playlists of more than 100 songs, and your private ones | Public Spotify songs, albums and playlists work from their link, no login needed |
| **USDB** ([usdb.animux.de](https://usdb.animux.de)) | Charts made by people, used before the AI makes one | Every new song gets an AI chart |

**Sign in with Spotify** opens Spotify in your browser, and that is all there is to it. Spotify allows only 5 people to sign
in to Singularity. Anyone else is told so and can keep using public links.

Enter the Soulseek username and press **Connect**; it asks for the password the first time. Tick *Connect when
Singularity starts* so downloads resume by themselves. The USDB password is stored encrypted for your Windows
account and is never shown again; to change it, type the new one and press **Save**.

### Folders

- **Your karaoke songs**: folders with UltraStar songs (a folder per song, each with a `.txt` file). Singularity
  only reads them. `D:\KARAOKE\songs` is used by itself when it exists.
- **New songs are made in**: where songs Singularity makes are kept. They're ordinary UltraStar folders.
- **Downloads go to**: where Soulseek downloads land before they become karaoke songs.

### Microphones

Open **Microphone** (or Settings → *Microphones and latency…*):

1. Tick each singer who joins (up to three) and pick their microphone. With a two-mic karaoke adapter (one stereo
   device), pick it for player 1 and press **Two-mic adapter**: player 1 becomes **Left** and player 2 **Right**.
   Separate microphones each use **Both**. Every singer has a level bar, so sing into a microphone to see whose it is.
2. Choose **Test** beside a singer, then sing or hum: the level bar should pass the gate line clearly, and a steady note should draw a flat line, not jump
   between octaves.
3. Run the **click test** with speakers (not headphones) to measure the microphone's delay, so scoring is fair.

If the click test hears nothing, Windows' *Audio enhancements* (echo cancellation) may be on for the microphone; turn
them off in the Windows sound settings.

## 2. Adding songs

Open **Add songs** and paste one of:

- a Spotify **song** link: becomes a single song in your library;
- a Spotify **album** or **playlist** link: every song in it (a playlist must be public; without a login Spotify shows
  only its first 100 songs);
- a **YouTube** link: the sound and the video both come from that video, without Soulseek;
- a **YouTube playlist** or a **SoundCloud** link: every song in it;
- songs as text, one per line: `Queen - Bohemian Rhapsody`.

**List file…** takes a list saved as CSV, M3U, TXT or JSON, for example from TuneMyMusic, Soundiiz or Excel.

A label under the box says what it recognised ("Spotify playlist", "12 songs"). Press **Add** or Enter
(Shift+Enter starts a new line).

Each song then goes through these steps, which you can follow on **Add songs** and **Downloads**:

| Step | What happens | Takes |
|---|---|---|
| Searching Soulseek | ORBIT's search finds the best file, lossless where possible | seconds |
| Downloading audio | The file downloads | seconds to minutes |
| Looking for a community chart | USDB is checked for a chart with 3 stars or more | a few seconds |
| Separating the vocals, Placing the community chart | With a community chart: it is fitted to your recording | 30–45 s on the GPU |
| Generating AI chart | Without one: the AI separates the vocals and makes a chart | 30–45 s on the GPU |
| Downloading video | The music video is found on YouTube (alongside the previous step) | 10–20 s |
| Ready | The song appears on the Sing page with a **NEW** badge | |

Songs are made one at a time, and the AI pauses while someone is singing so the game keeps the GPU.

Unfinished songs go on by themselves the next time Singularity starts. When there are more than 10, they wait instead:
**Make them now** on *Add songs* starts them. New songs you add are made as usual.

**Other ways in:**

- **Every download becomes a karaoke song** (on by default): songs downloaded from Search or elsewhere are made into
  karaoke songs too.
- **Make karaoke songs from my downloads**: turns everything already downloaded into karaoke songs, for example a
  playlist imported before.
- **Audio file…**: makes a song from a file on your PC.

Songs your collection already has are skipped, so nothing is charted twice.

### Quality grades

Every song Singularity makes gets a grade, shown on its card:

| Grade | Means |
|---|---|
| **A+** | A community chart, or an excellent AI chart, with a synced music video |
| **A** | Fully singable |
| **B** | Singable; some lines may be a little off |
| **needs checking** | The AI wasn't sure (an unusual language, hardly any lyrics found, a very busy mix) |

The grade comes from how sure the AI was of the words and the melody, whether the download matches the recording's
length, the video sync and the song's details. It was tuned on 50 human-charted songs.

## 3. Singing

Open **Sing**. Search by artist or title; the highlighted song previews (with its video when it has one). A song with
several versions (community and AI chart, solo and duet) shows how many on its cover; the arrows under the big cover, or
**Ctrl+Left / Ctrl+Right**, switch between them. Press **Sing** (or Enter, or double-click).

The whole page works from the keyboard: the arrow keys move over the covers, typing a letter starts a search, Down or
Enter goes from the search back to the covers, and Esc clears it.

**Finding songs.** Next to the search box: show only *New* songs, songs *With video*, *Duets*, *Community charts*,
*AI charts* or songs *Not sung yet*; pick a language; sort by artist, title, recently added, year or best score.
A card shows the song's best score once it's been sung.

**Another chart for a song.** Right-click a song's cover, or use the **⋯** button beside Sing: **Make an AI chart** makes one (for a song from your own
folders it becomes an extra version), and on an AI-charted song **Look for a community chart** tries USDB again.
Follow it on *Add songs*.

**Jukebox.** The shuffle button at the top (or *Listen, with lyrics and video* in a song's menu) plays songs with their lyrics and video and the
original vocals, no singing or scores: music between singers. When a song ends a random one from the list follows;
**N** skips to the next.

**Party mode.** *Party, 90 s each*, under the difficulty, plays about 90 seconds of each random song from the list,
starting just before the lyrics, and moves on by itself. A line being sung is finished first. You are scored while you
sing, but there are no results in between and nothing counts for the high scores. **N** skips ahead.

The settings for singing:

- **Difficulty**, under the Sing button: how far off still earns points: Easy up to 1¾ semitones, Medium up to 1, Hard up to ⅔. Within 20
  cents of the note is always full marks, and the closer you sing, the more you earn. Octaves never matter, and the
  first moment of a note (a scoop onto it) isn't held against you. For songs with separated vocals you are also scored
  against what the original singer actually sang: where a chart's note is a semitone or two off, singing it the way the
  artist did still counts. Starting notes on time matters a little too: a note first sung more than 0.12 s late
  costs part of its line's bonus (at most a quarter of it, from 0.4 s late), and the results say how much of your
  singing was on time.
- **Sing on**, behind the screen button at the top right: this window, or a projector or TV (see below).
- **Background colours**, in the same place and in Settings: from the song (its cover, or its music video while that
  plays), a ready-made gradient, or two colours of your own. A song's video always plays behind the notes and lyrics;
  the colours then tint the bands behind them.
- **Text size**, in the same place: the size of lyrics, notes and scores on the stage.

**Charts that may be wrong.** Each song Singularity makes is checked against the original singer: an AI chart's notes
the singer clearly sings elsewhere are moved there, and a card says "7 lines may be off" or "Chart doesn't match the
recording" when something is wrong (Show → *Charts to check* lists them). Any song with separated vocals is checked
again when you sing it, and the Sing page says so if the chart doesn't fit. Right-click a song to make a new chart.

**Fixing a chart.** Right-click a song Singularity made and choose **Fix the chart…**. The lines are listed on the
left (*check* marks those that don't match the original singer) and the selected line is drawn with the singer as
blue dots: the notes should sit on them. **Play** plays the line. Fixes:

- **Fit to the singer** finds where (and in which key) the whole chart matches the singer best, up to 10 s either way.
- **−100 / −20 / +20 / +100 ms** move the whole chart a little.
- For the selected line: **Use the singer's pitch** (moves the notes the singer clearly sings elsewhere), **Earlier /
  Later** by a beat, **Up / Down** a semitone.
- Click a note, then **Higher / Lower** to change just that one.

Every change can be undone. **Save** writes the chart and keeps the first version next to it as `song.txt.orig`.
Songs in your own folders aren't edited.

**While singing**

| Key | Does |
|---|---|
| Space or P | Pause (with buttons to carry on, start over or pick another song) and resume |
| S | Skip the intro (to three seconds before the first note) |
| V | Original vocals: off, quiet guide, full (for songs with removed vocals) |
| + / − | Bigger or smaller text |
| Esc | Back to song select |

The stage shows the notes in a lane, your voice as a dot with a trail (on the note is good), the lyrics with the sung
part coloured, and a rating after each line. The lane keeps one scale for the whole song, so a step of a semitone is
always the same height, and it glides up or down to each new line. What you sing fills the notes in your colour:
amber and a little higher when you were sharp, cyan and a little lower when flat.

**When to sing.** The bar along the bottom is a map of the song: your parts in your colour (with two singers, P1 on
the top half and P2 below), a duet partner's part in grey, and singing that isn't scored (backing vocals, ad-libs
the chart has no notes for) in faint white. The gap before the next coloured stretch is how long you can rest.
Before a line after a long wait, "in 8 s" counts down next to it, then three dots for the last moment. The lane
says when the singing you hear isn't yours: "P2 sings this part", or "Backing vocals: not scored". Rap notes are
striped and marked RAP: there only your voice counts, not the pitch; dashed notes are freestyle and not scored. Golden notes score double. After the song, the results show each
singer's score, notes, golden notes and line bonus, and the song's best scores at this difficulty: a place in the
top 10 shows as "New high score!" or "3rd best on this song". Singer names come from Settings → Singing. **R** sings
again, **Enter** returns to song select.

**Two or three singers.** Tick them on the Microphone page. Duet songs give each singer their own part (a third singer
joins part 1); any other song becomes a sing-off on the same notes. Two singers each get a lane, top and bottom, player
1 blue and player 2 red. Three singers, the third one green, share a lane: each note fills with a stripe per singer.

**Hearing the microphones.** The *Mic* button at the top while singing, or **M**, plays the microphones through the
speakers over the song: off, low, mid or loud. It is off at first, because a laptop's own microphone howls.

**Removing vocals.** Songs Singularity makes come with their vocals already separated. For your own collection,
choose **Remove the original vocals** in a song's menu, or **Remove the vocals from every song** behind the screen button: about 30 seconds a
song on the GPU, in the background. It pauses while someone sings, can be stopped and resumed, and keeps the PC
awake while it runs.

### Background dancers

With a **Kinect V2** (the Xbox One Kinect with its PC adapter, on a USB 3 port, and Microsoft's Kinect for Windows 2.0
runtime), each singer can have 1, 2 or 3 background dancers who earn them extra points. Choose how many under
**Dancers** on the Sing page; it is off until you do. The menu says whether the Kinect works and how many people it sees.

- **Join:** stand 2 to 4 metres in front of the Kinect and hold both hands above your head for a second. With several
  singers, player 1's dancers stand on the left as you face the screen, the last player's on the right.
- **Singers don't dance:** whoever holds a microphone still at their mouth for a few seconds is taken for a singer, and
  stays one for as long as the Kinect is on. People at the sides are recognised soonest. A singer behind a microphone
  stand isn't recognised, but only becomes a dancer by raising both hands. Wrong guess? Click the person in the Kinect
  check, or hold both hands up for four seconds to dance after all.
- **Does the Kinect work?** On the Microphone page, *Check the Kinect* looks at its software, connection, USB port and
  driver, says what to do about anything that is wrong, and shows live whom it sees and who is a singer.
- **Dance:** copy the dancers on screen as if they were your mirror image; both do the same. The coming poses slide
  towards the ring; be in the pose when it gets there. Your right glove is orange, your left one blue. The light around
  the dancers flares up when you hit a pose, in the singer's colour when there are one or two singers.
- **Gold moves:** up to four times in a song a pose comes up in gold. It counts four times as much.
- **Your own dance:** tick *Record my own dance in the next song*, start the song, hold both hands up and dance. From
  then on that is the song's routine, for as much of it as you danced (at least 15 seconds); the dancers on screen move
  the way you did. Recording again replaces it. Only the angles of your arms, legs and body are kept, in
  `%APPDATA%\Singularity\dances`; delete the song's file there to get Singularity's own moves back.
- **On screen:** choose where the dancers are: left and right over the video (the notes and words move in to make room),
  large behind the notes, or in a panel on the right. And how they look: in costume, neon or shadow. Every song has its
  own pair out of five crews.
- **Points:** a singer's dancers together earn up to 1,000 points on top of the 10,000 for singing, shared equally
  between the places, so an empty place earns nothing. Standing still earns next to nothing. The score includes the
  dancers' points; high scores are kept for the singing alone.
- **How many:** the Kinect follows six people at most, singers in its view included. So one singer can have 3 dancers,
  two singers 2 each and three singers 1 each. When the singers stand out of its view (tick that in the menu), two can
  have 3 each and three 2 each. Six people side by side need a wide room.

Singularity makes the moves itself for every song, on the song's own beat, and always the same ones for the same song, so
you can learn a routine. Repeated lines get the same moves, kept for them; fuller music gets livelier moves; and words
like *heart*, *fly*, *you* or *hands* (also in Dutch, German, French and Spanish) are acted out when they are sung. The Kinect's pictures are never read, only where people's joints are, and nothing is stored unless you record a dance.

## 4. The projector

Connect the projector or TV as a second display (Windows: *Extend*), then choose it under **Sing on** (the screen button on the Sing page). From then on:

- **Between songs** the projector shows song select for the room: the highlighted song large, its neighbours either
  side, the room lit in the cover's colour, and the music video playing in place of the cover during the preview.
  Use the keyboard while the projector window has focus: **Left/Right** move between songs, **Up/Down** between a
  song's versions, **Enter** sings.
- **While singing** the stage is full screen on the projector; the laptop keeps the controls.

Both screens share the same selection, so the laptop and the room can take turns choosing.

**Watched playlists.** When you add a Spotify playlist on *Add songs*, tick **Keep checking this playlist for new
songs**: every 30 minutes (and shortly after Singularity starts) the playlist is checked again, and songs added to it
on Spotify are downloaded and made into karaoke songs by themselves. Handy for a shared "karaoke" playlist before a
party. Songs the collection already has are skipped. The playlists are listed on *Add songs* with **Check now** and
**Stop watching**.

**The party queue.** Who sings what next. Press the queue button beside Sing (the song goes under the name typed in
the *Up next* bar at the bottom of the Sing page), or let guests add themselves from their phones. The projector shows the next
three singers; **Sing next** starts the top one, under that singer's name (results and high scores say who sang).
Each singer can have three songs waiting. The queue survives a restart.

**Phones.** Turn on Settings → Phones → *Guests pick songs and join the queue from their phone*. A QR code appears on
the projector: guests on the same Wi-Fi scan it, type their name once, search the songs and tap **Sing this**. Nothing
to install. Only phones on your network with the code's key get in, and the key changes every time Singularity starts.
The first time, Windows asks whether Singularity may use the network: allow it for private networks.

**Song requests.** A guest who can't find a song asks for it on the same page, by artist and title. Singularity
downloads it and makes the karaoke song by itself, as on *Add songs*, where you can follow it. When it's ready the
guest's phone says **Your song is ready** with a **Sing this** button (and a sound, and a buzz on Android), and the
projector shows it as *New* between songs for ten minutes. The phone can only say so while the page is open: a locked
phone shows it when it's unlocked. New songs are made between songs, not while someone sings, so on a busy night a
request can take a while. Each guest can have three requests on their way, and the room twenty. To switch requests
off, untick *Guests may request songs that aren't here* under Settings → Phones.

## 5. Downloads

**Downloads** lists every song on its way, with one status from *Searching Soulseek* to *Ready to sing*, and counts
of songs on their way, becoming karaoke, ready and failed. **Retry failed** searches Soulseek again for songs that
couldn't be downloaded. The **Advanced** switch shows ORBIT's full download center (peers, priorities, quality
profiles).

## 6. Troubleshooting

| Problem | What to do |
|---|---|
| "No microphone" while singing | Check the Microphone page; replug the microphone and pick it again |
| The score stays low though you sing well | Run the click test on the Microphone page; try Easy; check that the level passes the gate line |
| Songs stay at *Searching Soulseek* | Check that Soulseek is connected (Settings → Accounts) |
| A song fails at *Couldn't be downloaded* | Nobody on Soulseek shared it at that moment; **Retry failed** later |
| No AI charts, no vocal removal | Settings → System shows whether the AI worker is installed; **Check and install…** there installs it (several GB) |
| No music videos | Settings → System shows whether yt-dlp is installed; *Find the music video* must be on |
| "No Kinect found" | The Kinect needs its own power supply and a USB 3 port, and takes up to 10 seconds to wake up. *Check the Kinect* on the Microphone page says what is wrong |
| The Kinect stops every few seconds | Windows' audio enhancements on the Kinect's microphone: in the recording devices, open *Microphone Array (Xbox NUI Sensor)*, *Advanced*, and untick *Enable audio enhancements* |
| A dancer keeps losing their place | Stand further back and apart: someone hidden behind another dancer isn't seen |
| The video is dimmed | It's a different version of the song (another edit, a long intro), so it plays as a backdrop instead of in sync |
| A Spotify link can't be read | Make the playlist public (playlists Spotify made just for you can't be read), or paste the songs as `Artist - Title` |
| The window closed but Singularity still runs | Closing hides it to the tray (downloads carry on); use the tray icon's **Exit** to quit |

## 7. Where things are kept

| What | Where |
|---|---|
| Settings | `%APPDATA%\Singularity\config.ini` |
| Library database | `%APPDATA%\Singularity\library.db` (backed up at every start to `Backups\`) |
| Soulseek, Spotify and USDB logins | `%LOCALAPPDATA%\Singularity\` (encrypted for your Windows account) |
| Logs | `%LOCALAPPDATA%\Singularity\logs\` |
| Removed vocals for your collection | `%LOCALAPPDATA%\Singularity\stems\` |
| Songs being made | `%LOCALAPPDATA%\Singularity\staging\` (cleared when a song is done) |
| AI models | `%LOCALAPPDATA%\Singularity\models\` |
