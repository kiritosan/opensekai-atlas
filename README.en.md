<img src="docs/images/app-icon.png" width="96" alt="Open Sekai Atlas icon" />

# Open Sekai Atlas

[简体中文](README.md) · **English** · [日本語](README.ja.md)

Open Sekai Atlas is an open-source falling-note rhythm game built around community-made charts. Search for, preview and download charts in-game, or import your own packages. Charts downloaded to your library can be played offline. The game runs on Android and iOS / iPadOS. Every feature is free, with no ads or memberships.

This project extensively refactors and builds on the upstream [cubeww/OpenSekai](https://github.com/cubeww/OpenSekai).

**Current Version 1.1.6** · [Download (Android / iOS)](https://github.com/Whirlw/opensekai-atlas/releases) · [How to play a chart](docs/guides/play-a-chart.md)

The interface is available in the original Simplified Chinese and 12 other languages, all machine-translated. The English and Japanese layouts have been checked page by page; the other 10 languages have only been spot-checked. If you find a translation problem, report it from "Improve Translation" on the "Language" page in "Settings". Most of the linked documents are in Chinese.

## Features

### Modern Interface

The dark, flat interface takes its accent color and glow from the current cover art. "Home", "Library", "Servers", the results screen and "Shop" all use the same cards and buttons. Turning pages, expanding cards and pressing buttons trigger quick, springy animations, and the splash screen, results screen, course certification and achievement unlocks each have their own animation. Choose from 12 themes in "Shop" to change the color scheme and card shapes. [UI style guide](docs/reference/ui-style-guide.md)

<img src="docs/images/promo/en/ui.webp" width="640" alt="The new interface: Library, Servers, Shop, Settings and more" />

### Find Charts In-Game

Add a Sonolus server to browse its "Recommended" sections or find charts with keywords and advanced filters. Open a chart's details page to preview it, read comments and check the leaderboard, then download it, update it or play it right away. With "Play Now" you can play a chart without downloading it first and save it to your library afterward. You can also add chart download sites. [Using servers](docs/guides/server-chart-downloads.md)

<img src="docs/images/promo/en/servers.webp" width="640" alt="Add a Sonolus server, browse community charts, then preview, download or play them" />

### Native Support for Next SEKAI-Family Charts

The game supports Open Sekai packages and charts in the Next SEKAI, Next RUSH and NextRUSH+ formats. Charts from the official Next SEKAI server can be played directly or downloaded to your library. The built-in engine supports speed changes, curved hold notes, colored guide lines, down flicks and damage notes. By default, charts that have dynamic stages or nonzero note heights and pass the compatibility check are played on the Next SEKAI engine. [Playing and downloading from servers](docs/guides/server-chart-downloads.md) · [NextRUSH+ compatibility](docs/architecture/next-rush-compatibility.md) · [Chart package format](docs/architecture/chart-package.md)

<img src="docs/images/promo/en/charts.webp" width="640" alt="Next SEKAI-family charts: colored guide lines, down flicks, damage notes" />

### Resource Packs and Gameplay Settings

Import resource packs to replace note skins, hit effects, judgment displays, lanes, the HUD, sounds and backgrounds by category, and use "Mix & Match" to combine parts from different packs. Adjust "Scroll Speed", "Judgment Offset", simultaneous lines, 2D MV brightness, and music and sound effect volume. The frame rate can match your display or be capped at 90, 120, 144, 165, 185 or 240 FPS; actual performance depends on your device. On iPhones and iPads with ProMotion, the game can run at up to 120 Hz. [Resource pack screen](docs/architecture/resource-pack-screen.md) · [Settings](docs/reference/live-settings.md)

<img src="docs/images/promo/en/skins.webp" width="640" alt="Resource packs: note skins, hit effects, judgment displays and backgrounds" />

### Ranking Score and Achievements

The results screen shows your score, grade, max combo and judgment breakdown. Results from charts you finish in Manual Play are saved on your device. The ranking points from your Best 30 charts add up to your Ranking Score, and a rank badge shows which range it falls in. Playing also unlocks achievements, medals and avatars. [Achievement rules](docs/reference/achievement-rules.md)

<img src="docs/images/promo/en/ranking.webp" width="640" alt="ALL PERFECT results, player ranks based on Ranking Score, and achievements" />

### Courses

Create a course from several charts and a set of pass requirements, play the charts back to back, and earn a course medal when you pass. Copy a course as text to share it; anyone who pastes the text can save the course. If you return to the game after copying a course, the game asks whether you want to import it.

<img src="docs/images/promo/en/dan.webp" width="640" alt="Make and share your own courses" />

### More

- **Manual Play and Autoplay.** Play tap, hold, flick and trace notes yourself, or use Autoplay to watch the whole chart in action. You can pause, resume or restart during play.
- **Clip Practice.** Pick a segment of a chart and practice it repeatedly at a sequence of speeds.
- **Shop.** Use the coins you earn by playing to buy avatars, themes and animated backgrounds.
- **Manage Your Library.** Import, export or delete packages, sort by title, level or date modified, and switch between grid and list views. The library remembers your sort order, grouping and view. It supports Open Sekai packages (`.oskp`, or a `.zip` in the same format); in the desktop editor you can also import a folder.
- **Request Ranked Status.** Open an issue in this repository to request Ranked status for a chart on another Sonolus server. If approved, the chart becomes Ranked in the next release, and your results on it count toward your Ranking Score. [Request Ranked](CONTRIBUTING.md#申请-ranked)
- **Custom Course Medals.** Request a specially drawn course medal for a course you've finalized. If approved, the medal arrives in the next release. [Special course medals](CONTRIBUTING.md#段位特殊奖牌)
- **Resource Pack Editor.** Create and edit resource packs in your browser. Preview notes, judgment text and hit effects as a chart plays, then export a ZIP file and import it straight into the game. [Use it online](https://opensekai-skin-editor.pages.dev/) · [Source](https://github.com/Whirlw/opensekai-skin-editor)

## Getting Started

1. Download the installer for your platform from [GitHub Releases](https://github.com/Whirlw/opensekai-atlas/releases).
   - **Android**: Download `OpenSekaiAtlas-v<version>.apk` and install it directly. It is built for ARM64 devices running Android 8.0 (API 26) or later.
   - **iOS / iPadOS**: Download `OpenSekaiAtlas-v<version>-unsigned.ipa`. The game requires iOS 16.0 or later. It isn't available on the App Store, and the IPA is unsigned. Use Sideloadly, AltStore or SideStore to sign and install it with your own Apple ID; with a free account you'll need to re-sign the app every 7 days. Devices that support TrollStore can install it directly. [iOS installation](docs/operations/ios-build.md#安装)
2. If you already have packages, open "Library" from "Home" and tap "Import" to pick a `.zip` or `.oskp` file. To find new charts, open "Servers" from "Home", add the Sonolus server you use, and open a chart's details page to download or play it. [Using servers](docs/guides/server-chart-downloads.md)
3. In "Library", choose "Manual Play" or "Autoplay". The first time you play, you can adjust "Scroll Speed" and "Judgment Offset" in "Settings".

## Running from Source

Open the repository in **Unity 6000.7.0f1**, open `Assets/Game/Scenes/Library.unity` and click Play. [Setup and running](docs/getting-started/build-and-run.md) · [Android build](docs/operations/android-build.md) · [iOS build](docs/operations/ios-build.md) · [Developer docs](docs/README.md) · [Contributing and filing issues](CONTRIBUTING.md)

## License

The code is under the MIT License; Source Han Sans is under the SIL Open Font License 1.1. The art and audio distributed with the project were made for it or are CC0, and third-party libraries and assets are distributed under their own licenses. The music, charts and cover art in community packages are subject to their respective licenses. [MIT License](LICENSE) · [Asset provenance](docs/operations/asset-provenance.md)
