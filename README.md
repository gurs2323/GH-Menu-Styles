# Hero Skins

**The all-in-one companion for Clone Hero.** Classic game looks, songs, videos and a song maker, set up in one click.

Make [Clone Hero](https://clonehero.net) look like the rhythm games it grew out of, and add songs to it in a few clicks, from your PC or your phone.

It comes in two parts, in one download:

- **The mod** restyles Clone Hero's menus, song list and gameplay HUD after Guitar Hero III, Guitar Hero Live and Rock Band 4. Switch styles while you play.
- **Studio** is a Windows app that installs the mod, finds songs and music videos, and makes new songs.

| Guitar Hero III | Guitar Hero Live | Rock Band 4 |
|---|---|---|
| ![Guitar Hero III song list](docs/images/songs-gh3.jpg) | ![Guitar Hero Live song list](docs/images/songs-ghlive.jpg) | ![Rock Band 4 song list](docs/images/songs-rb4.jpg) |

The highway and HUD change with the style too:

| Guitar Hero III | Guitar Hero Live | Rock Band 4 |
|---|---|---|
| ![Guitar Hero III gameplay](docs/images/gameplay-gh3.jpg) | ![Guitar Hero Live gameplay](docs/images/gameplay-ghlive.jpg) | ![Rock Band 4 gameplay](docs/images/gameplay-rb4.jpg) |

## Get started

You need Windows 10 or 11 (64-bit) and Clone Hero. The mod is made for Clone Hero **1.1.0.6161**.

1. Download **Hero Skins Studio.exe** from the [Releases page](../../releases/latest). Put it anywhere you like.
2. Open it. Windows may say it protected your PC, because the app isn't signed. Choose **More info**, then **Run anyway**.
3. Click **Set everything up**. If Studio can't find Clone Hero, pick its folder first.
4. Click **Start Clone Hero**. The first start can take a few minutes: a text window shows the progress, and the game may look frozen. Let it finish. The text window won't come back after that.
5. Press **F6** or **F7** in the game to switch styles.

![The Setup page](docs/images/setup.png)

Setup downloads about 250 MB: the mod loader (BepInEx), the highway and HUD mod ([GHLarp](https://github.com/arceuss/GHLarp), by arceuss) and the music and video tools (yt-dlp and ffmpeg), each from its own official page. You don't have to install anything else.

**Already have Clone Hero, BepInEx or GHLarp?** Do the same steps. Studio finds what is installed, keeps it as it is, and only adds what is missing. Your GHLarp settings and themes are not changed; Studio adds three themes of its own beside them.

**Used it when it was called GH Menu Styles?** Download Hero Skins Studio and open it while Clone Hero is closed. It moves the mod, your styles, your logos and your settings to the new name by itself. You can then delete the old Studio file.

## What you can do

### Change the look of the game

Press **F6** and **F7** in Clone Hero to go through the styles. Your choice is remembered.

![The style picker](docs/images/picker.jpg)

The main menu changes too:

| Guitar Hero III | Guitar Hero Live | Rock Band 4 |
|---|---|---|
| ![Guitar Hero III main menu](docs/images/menu-gh3.jpg) | ![Guitar Hero Live main menu](docs/images/menu-ghlive.jpg) | ![Rock Band 4 main menu](docs/images/menu-rb4.jpg) |

To change a style, open **Styles** in Studio, pick one, edit its colours or fonts, and click **Save**. If the game is open, it updates right away. Eight more styles are included: to see them all, empty the **Shown Styles** box in **Mod settings**.

![The Styles page in Studio](docs/images/styles.png)

### Use your own logo

The cards that say "Guitar Hero 3 Logo" and so on are placeholders. To put your own picture there:

1. Open **Styles** in Studio and pick a style.
2. Click **Add your logo…** and choose a picture. A PNG with a see-through background looks best.

It appears right away, even if the game is open. **Remove logo** brings the placeholder back. If you'd rather have plain lettering, click **Use text instead**, then **Save**.

### Get songs

Search a large library of charts made by the community, pick one or more, and click **Add selected song**. Studio marks the songs you already have and can look for a music video to play behind each one.

![The Get songs page](docs/images/get-songs.png)

### Make a song nobody has charted

1. Open **Make songs** and paste a Spotify, Apple Music or YouTube link, or type the song's details.
2. Click **Find the song on YouTube** and pick the right recording, or choose a music file from your PC.
3. Leave **Auto-chart it** ticked to get a first draft for guitar, bass and drums.
4. Fix up the notes in [Moonscraper Chart Editor](https://github.com/FireFox2000000/moonscraper-chart-editor). Studio can install it for you.

An automatic chart is a starting point. The timing is usually good, but the notes are rougher than in a chart made by a person.

![The Make songs page](docs/images/make-songs.png)

### Add songs from your phone

Good for parties: guests can add songs themselves.

1. Open **Phone** in Studio and click **Turn on**. If Windows asks about network access, allow it.
2. Scan the QR code with a phone on the same Wi-Fi.
3. Search for a song and add it, or use **Make a song** with a Spotify, Apple Music or YouTube link.

Only people with the QR code can add songs. Click **New QR code** to stop the old one from working.

<p>
  <img src="docs/images/phone-get-songs.jpg" width="270" alt="Getting songs on a phone">
  <img src="docs/images/phone-make-a-song.jpg" width="270" alt="Making a song on a phone">
</p>

### Add music videos

**Song videos** lists your songs and shows which have a video. Pick a song to find one, or click **Fetch missing videos** to go through them all. Studio lines each video up with the song.

### Highways and HUD

[GHLarp](https://github.com/arceuss/GHLarp) draws the note highway and the gameplay HUD, and Setup installs it for you. GHLarp has no Rock Band 4 or Guitar Hero Live look, so Studio draws those themes on your PC during Setup. Each menu style then gets its matching highway and HUD.

GHLarp reads its theme when the game starts. After you switch style with F6 or F7, press **F9** to restart Clone Hero so the highway and HUD change too.

**Highways & HUD** in Studio chooses which look goes with each menu style. A moving **gameplay preview** at the top of that page shows the highway, frets, notes and HUD for any style before you start the game; pick a style and a highway image, and tick Star power to see that too. For the Guitar Hero Live look, also pick the **GH Live See-Through** or **GH Live Fretboard** highway in the game, in your player menu under **Highway**.

## If something doesn't work

| Problem | Try this |
|---|---|
| New songs don't show up | In Clone Hero, go to **Settings** and choose **Scan Songs**. |
| YouTube searches or downloads fail | Open **Setup** and click **Update yt-dlp**. YouTube changes often. |
| Studio can't change the game folder | Move Clone Hero out of Program Files, for example to Documents, then pick it again in **Setup**. |
| The styles don't appear in the game | Check that every step in **Setup** has a tick, then restart Clone Hero. |
| The phone can't open the page | Put it on the same Wi-Fi as the PC, and allow Studio through Windows Firewall. |

## Remove it

Close Clone Hero and delete the `BepInEx` and `dotnet` folders, `winhttp.dll`, `doorstop_config.ini` and `.doorstop_version` from the game folder. This also removes any other BepInEx mods. Then delete the Studio app. Your songs stay where they are.

## Good to know

- This is a fan project. It isn't made or approved by the makers of Clone Hero, Guitar Hero or Rock Band, and those names belong to their owners.
- The styles are original look-alikes drawn by the mod. No logos, artwork or fonts from those games are included, which is why the logos are placeholders.
- Spotify and Apple Music links only supply a song's details. Only download music and videos you have the right to use.

## Searching without a keyboard

The **Search** button in the song list (blue) can work three ways. Pick one with **Search With** under **Mod settings**:

**On-screen keyboard** (the default). The search box shows letters, and the list jumps as you spell a song, artist, album or genre:

| Button | Does |
|---|---|
| Strum | Move along the letters |
| Orange | Jump down a row |
| Green | Pick the letter |
| Yellow | Space |
| Red | Delete; with nothing spelled, close |
| Blue | Change what is searched: Anything, Song, Artist, Album, Genre |

Pick **DONE** (or Red on an empty box) to close it and stay on the song you found. With Artist, Album or Genre chosen, the list is also sorted that way, so everything that matches sits together.

**Voice.** The box listens for a few seconds instead:

- Say an **artist**, **song**, **album** or **genre** from your library. The list jumps to it. For an artist, album or genre it also sorts the list that way, so everything by them is together.
- Say **"sort by artist"**, or song, album, genre, year, charter, playlist, length or date added.
- It uses the speech recognition built into Windows, in English. Nothing you say leaves your PC, and the microphone is only opened when you press Search.
- It only knows the names in your own song library, which is what makes it accurate.
- The game's sound is turned down while it listens. If the box says there is no sound from the microphone, check that it isn't muted in Windows.
- A laptop with its lid closed hears poorly. Use a headset or USB microphone when you play on a TV.

**Typing only.** Clone Hero's own search box, for a real keyboard.

## Playing on a TV

Two switches under **Mod settings**, in **While you play**, help when a laptop is plugged into a TV:

- **Open Studio when Clone Hero starts.** Studio opens minimized with the game, so the phone page is ready.
- **Keep the laptop on with the lid closed.** While Clone Hero is open and the laptop is plugged in, closing the lid does nothing. When Clone Hero closes, Studio puts Windows' own lid setting back.

The lid switch works while Studio is open, so turn on both. Both are off until you turn them on.

## For developers

You need the .NET 8 SDK or newer, and a Clone Hero folder that has been started once with BepInEx installed.

```powershell
# 1. the mod (also copies it into that game folder)
dotnet build HeroSkins -c Release -p:CHDir="D:\path\to\Clone Hero"

# 2. Studio, as one file with the mod inside
dotnet publish HeroSkinsStudio -c Release -r win-x64 --self-contained true -p:CHDir=NONE -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

[Mod details](docs/MOD-DETAILS.md) covers the style files and how the mod works.

## Thanks

[BepInEx](https://github.com/BepInEx/BepInEx), [GHLarp](https://github.com/arceuss/GHLarp), [Moonscraper](https://github.com/FireFox2000000/moonscraper-chart-editor), [Chorus Encore](https://www.enchor.us) and [Bridge](https://github.com/Geomitron/Bridge), [yt-dlp](https://github.com/yt-dlp/yt-dlp) and [FFmpeg](https://ffmpeg.org).
