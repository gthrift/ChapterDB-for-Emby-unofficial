# ChapterDB for Emby (unofficial)

Fills in chapter names for movies and episodes from [ChapterDB](https://chapterdb.net), and optionally intro and credits skip markers. Not affiliated with ChapterDB, Emby or TheIntroDB.

One DLL for Emby Server 4.9 and 4.11 (tested on 4.9.1.90 and 4.11.0.28).

## Install

1. Copy `Emby.Plugin.ChapterDB.dll` into Emby's `plugins` folder:
   - Linux: `/var/lib/emby/plugins/`
   - Docker: `/config/plugins/`
   - Windows: `%AppData%\Emby-Server\programdata\plugins\`
2. Restart Emby Server.
3. Create a free account and an API key with the `read` permission on chapterdb.net.
4. Open **ChapterDB** under **Advanced** in the dashboard menu, enter the key and turn on **Dry run** for the first try.
5. Run **Scheduled Tasks → Get chapters from ChapterDB** and look for `ChapterDB` lines in the server log. Turn dry run off when you are happy.

To try it on one library first, select the others under **Libraries to skip**.

## What it does

| The file has | Result |
|---|---|
| No chapters, or Emby's generated ones | Filled from ChapterDB |
| Generic names ("Chapter 1") | Names are added at the file's own times, if those line up with ChapterDB's |
| Generic names, evenly spaced | Treated as placeholders and replaced |
| Real names | Left alone |

- If ChapterDB had chapters, used or not, an item is not looked up again for 90 days. If ChapterDB does not know it, it waits 14 days. Both are settings.
- ChapterDB charges one API unit for a lookup that finds chapters. Finding nothing is free up to 2,000 times a day, as long as you have units left. A free account has 500 units a month.
- Repeated lookups that use units are spread out: each day takes only as many as needed to get through all of them once per waiting period (at least 10), oldest first. Free ones are limited to about 1,500 a day. New and replaced files are looked up at the next run.
- Times line up when every chapter is within 2 seconds of its own counterpart. With 10 or more chapters, one in ten may be off; those keep their name. A constant shift of up to a minute or PAL speed is corrected for, if there are at least five chapters after the start and all of them then fit within half a second.
- Chapters count as evenly spaced if there are at least four and all fall on multiples of one interval of a minute or more. Up to half of the marks may be missing.
- "Possible" matches (same title and similar length) only add names by default, and only if the times line up. See [Accepted matches](#accepted-matches).
- Outages and rate limits never count as "not found". When your units or the daily limit are used up, later runs continue.
- "Found, but not a usable match" means ChapterDB had something, but it was too uncertain, did not line up with the file, or added nothing. The tab says which.
- Replacing a file or changing the match settings triggers a new lookup.
- If Emby resets the chapters, they are put back from a local copy.
- If ChapterDB withdraws a set, the original chapters return at the next lookup.

## Accepted matches

This setting is how sure ChapterDB must be that its chapters fit your file. ChapterDB rates every match:

| Rating | Meaning |
|---|---|
| Exact | ChapterDB knows this very file by its fingerprint. Remuxing or converting a file changes the fingerprint |
| Confirmed | Another copy that ChapterDB has confirmed as compatible |
| High confidence | Another copy with the same title, length and chapter layout, backed by other evidence |
| Possible | Another copy with the same title and a similar length, or a PAL version. It may be cut differently |

The options:

| Option | Accepts | Good for |
|---|---|---|
| **Exact file only** | Exact | Untouched files. Remuxed or converted ones are rarely found |
| **Exact, confirmed and high confidence** (default) | Those three, and "possible" matches if the file's own chapter times line up | Most libraries, including remuxed files |
| **Everything, including possible matches** | All four | Filling as many files as possible, at the risk of chapters that are seconds or minutes off |

The last two only differ in what happens with a "possible" match:

| The file has | Default | Everything |
|---|---|---|
| No chapters, or Emby's generated ones | Left alone | Filled, unchecked |
| Generic names, evenly spaced | Left alone | Replaced, unchecked |
| Generic names, only one chapter after the start | Left alone | Named if the times line up |
| Generic names, two or more chapters after the start | Named if the times line up | Named if the times line up |
| Real names | Left alone | Left alone |

## Movies & TV shows tab

Lists every scanned movie and episode with its status, last check and next check. Sort by selecting a column header, search titles, and filter by type or status. 100 items are shown per page.

- Select a status to see the reason, for example that the only match was "possible" or that the chapter times do not line up. The server log has the same reasons, also for dry runs. The search box searches them too.
- **Last checked** is the last lookup on ChapterDB. "Never" means no lookup was needed or it has not had its turn yet.
- **Next check** is the earliest date; the lookup happens at the first run after it.
- Libraries under **Libraries to skip** are neither scanned nor listed. Chapters applied before you skipped a library stay, and **Restore all original chapters** still covers them.
- Dry runs are not listed.
- Only administrators can open it.

## Skip markers and TheIntroDB

Set separately for TV shows and movies:

- **TheIntroDB only** (default for TV): ChapterDB adds no markers.
- **TheIntroDB first** (default for movies): ChapterDB fills gaps once an item has been in the library for 14 days.
- **ChapterDB first**: also replaces TheIntroDB's markers, only when ChapterDB knows the exact file.

Markers from Emby or added by hand are never replaced. Intro and credits are decided separately, and one intro never mixes two sources. Once ChapterDB has filled a gap, TheIntroDB's default settings protect that marker; run **Remove ChapterDB skip markers** to give TheIntroDB another chance.

## Scheduled tasks

| Task | Runs |
|---|---|
| Get chapters from ChapterDB | Daily, and after every library scan |
| Restore all original chapters | By hand. Run this before uninstalling to undo everything |
| Remove ChapterDB skip markers | By hand |
| Clear not-found list | By hand. Also allows lookups again for items you restored |

## Where data is kept

In Emby's program data folder. Video files are never modified.

- `plugins/configurations/ChapterDB.json`: settings, including the API key in plain text
- `data/chapterdb/state.json`: status of each item
- `data/chapterdb/chapters/<item id>.json`: original and applied chapters of changed items

Items missing from the library for 30 days are forgotten.

## Privacy

Lookups send the file's fingerprint, size and length, and its title, year and IDs. Nothing else is sent; the plugin does not upload chapters. File names and paths are never sent.

## Pages

`src/Web` holds two plain pages, Settings and Movies & TV shows. They are built into the DLL and load nothing from outside the server. They use the admin-only addresses `ChapterDB/Settings` and `ChapterDB/Items`, and share a tab bar through the web app's internal `mainTabsManager`. If a future Emby version drops that, the pages show plain links to each other instead.

## Build and test

    dotnet build src -c Release
    dotnet test tests

## Licence

MIT, see [LICENSE](LICENSE). It covers this code only. Chapter data comes from ChapterDB and falls under its own terms.
