# Fork changelog

Fork-only: do not upstream this file. The release workflow publishes the section
whose heading matches the tag (`## 0.3.0.4` for `v0.3.0.4`) and appends the
Full Changelog compare link. Add the section before tagging; the workflow fails
if it is missing. `CHANGELOG.md` stays upstream's.

## 0.3.0.5

### Downloads

- **Down to the collection.** Albums and playlists downloaded whole now sit as cards above the loose songs, each saying whether it is here whole or how much is left. A card opens that collection's own view, which works without a connection, and its menu can fetch the missing songs or remove the rest. Downloads made before the cards existed get one the first time their page is opened.
- **Ready Offline only offline.** The sidebar hides Ready Offline while this PC has a connection and brings it back when it does not.
- **Room before a download.** Settings → Storage now reports the free space on the drive that holds downloads and the listening cache, and a download that would fill it asks first — or does not start when almost nothing is left.
- **Covers that stay.** Cover art is cached on disk, up to about 200 MB, and drawn from there when the network is slow or absent. Downloaded collections keep their covers when the cache is cleared, Clear retries the covers that failed, and Settings → Storage shows how much the covers take.
- **Playlist covers repair themselves.** A saved playlist whose cover came from an expired YouTube Studio link takes the fresh one from its page and from account sync instead of staying blank.
- A playlist's rows show each song's own cover, while an album keeps the plain table under its single cover. The card shelf lines up with its heading, and drive sizes read in terabytes.

### Library

- **Songs is the library view.** Songs lists every track in the library, newest saved first, and adds A–Z and Z–A to the existing sorts. Recently Played groups every play under its day, and Play and Shuffle take each song once.
- **A collapsible sidebar.** Sections fold to their headers, playlists sort like the library, and the shortcuts have new marks. Last.fm can be hidden from the sidebar without disconnecting it or stopping scrobbles.

### Playlists

- **YouTube Music playlists, edited here.** New playlists go to the account by default, and an account playlist can be shown, renamed, filled, and deleted from its page. Playlists made on this PC can be moved to YouTube Music in one step.

### Player

- **Scroll the volume.** The wheel over any volume slider changes the volume one notch at a time, without scrolling the page underneath.
- **A quieter sidebar in Now Playing.** Settings → Appearance can fold the sidebar to its icons when Now Playing opens and unfold it again when you leave. Off by default.

### Lyrics

- **No lyrics, said plainly.** An instrumental no longer shows the Chinese notice some providers send ("此歌曲为没有填词的纯音乐，请您欣赏"); it shows that the song has no lyrics, and a notice kept from before is dropped.
- **Headings out of the words.** Some providers put the song's name and the people who made it above the first line; those lines come off the top, and the credits move to the end beside the provider's own.
- **Follow along from the intro.** The first line is current when a song starts inside an instrumental intro, so the follow pill has something to follow.

## 0.3.0.4

### Lyrics

- Lyrics now prefer the finest sync available — syllables, then words, then lines, then plain text — instead of whichever source answers first. A coarser answer waits briefly for a richer one, and an older coarse cache entry is no longer reused.
- Named looks now carry their own size and line spacing: **Koda** 40 / 32, **Expressive** 44 / 36, **Minimal** 32 / 40. Moving either slider switches the look to **Custom**, and saved named looks pick up the new defaults.
- **Expressive** now dims the lines around the sung one to 0.1.
- Fixed lyrics after a seek or jump: the window is rebuilt at the landing line, so opening lyrics after Now Playing no longer leaves the next line missing, and rows that are already painted are not repainted.

## 0.3.0.3

First fork release, based on upstream 0.3.0 plus upstream beta's video mode and
smooth motion work.

- Removed the global hand-cursor handler that flashed clickable surfaces and broke the lyrics hover box.
- Shelf card subtitles stay on one line, so a long artist line cannot resize the Recently played row.
