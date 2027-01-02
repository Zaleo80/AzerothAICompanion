# AzerothAICompanion

[![WoW:Forever API check on Develop](https://github.com/Zaleo80/AzerothAICompanion/actions/workflows/wow-api-forever.yml/badge.svg?branch=Develop&event=push)](https://github.com/Zaleo80/AzerothAICompanion/actions/workflows/wow-api-forever.yml?query=branch%3ADevelop+event%3Apush)
[![WoW:Retail API check on Develop](https://github.com/Zaleo80/AzerothAICompanion/actions/workflows/wow-api-retail.yml/badge.svg?branch=Develop&event=push)](https://github.com/Zaleo80/AzerothAICompanion/actions/workflows/wow-api-retail.yml?query=branch%3ADevelop+event%3Apush)

[Collector checks](CONTRIBUTING.md#collector-code-quality) use LuaLS and Ketho’s WoW API definitions alongside separate Blizzard API declarations for each client. The Retail job also checks the full Ketho Mainline library.

*Your journey. Your goals. Your AI companion.*

AzerothAICompanion is a Windows companion for World of Warcraft. Tell it how you like to play, then use the advice and map together to decide what to do next.

**[Combat safeguards, data flow and Blizzard’s rules](https://azerothaicompanion.com/trust.html)** · [Inspect the release code](https://azerothaicompanion.com/trust.html#review) · [Technical discussion](https://github.com/Zaleo80/AzerothAICompanion/discussions/6)

No real-time combat decisions. No gameplay automation. No external commands or messages into WoW.

In 0.10.1, the Collector can still display data during combat and flags combat lockdown for Windows. The mandatory pause for both display modes is planned for **0.10.2** on Forever and Retail. Blizzard has not confirmed that external decoding of the display is permitted.

**[Watch the 79-second walkthrough on YouTube](https://youtu.be/wcpQIImhqv4)** · See how a paladin with twenty minutes to play gets a three-step plan and follows the route from Sentinel Hill to The Deadmines.

[![World of Warcraft on the left and AzerothAICompanion showing advice and a route through Westfall on the right](website/assets/westfall-video.jpg)](https://youtu.be/wcpQIImhqv4)

**The current version fully supports only WoW:Forever.** Support for **WoW:Retail is still in beta**. We’ll release version 1 only if Retail support is stable and adds real value for players.

**We especially need patient Retail testers.** If you can try a route or follow a quest recommendation, [tell us how it went on GitHub](https://github.com/Zaleo80/AzerothAICompanion/discussions). What helped? Where did the advice or map lead you astray? Please leave out character names and personal details.

## The more you play, the better your companion gets.

Your companion remembers your goals and uses your progress to suggest what to do next. With automatic adaptation enabled, it can also adjust its advice to match how you play across sessions.

**[Website](https://azerothaicompanion.com/)** · **[How to get started](https://github.com/Zaleo80/AzerothAICompanion/discussions/2)** · [Community](https://github.com/Zaleo80/AzerothAICompanion/discussions) · [Announcements](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/announcements)

**[Download for Windows x64](https://github.com/Zaleo80/AzerothAICompanion/releases/latest/download/AzerothAICompanion.exe)** · [Release files and checksums](https://github.com/Zaleo80/AzerothAICompanion/releases/latest)

The Windows app includes the Collector. No separate download is needed. Visit the [official Collector page on CurseForge](https://www.curseforge.com/wow/addons/azerothaicompanion-collector) to check available versions or use the CurseForge app to manage updates.

Version **0.10.1** moves overlapping pins away from routes and place names where space permits. Red arrows point to the source locations. Type `/ai` in the standalone Collector for Windows setup instructions. The starter guide covers ChatGPT sign-in, Collector installation and your first character.

**AzerothAICompanion works with your existing ChatGPT account, including Free and Go.** With ChatGPT Plus or Pro, more capable models can help the companion plan further ahead and suggest a better order for quests, travel and other goals. Usage limits vary by plan.

## Inside the companion

![A checklist of next steps beside the Stormwind map and Chat](website/assets/stormwind-focus.png)

| Plan a trip from Menethil Harbor | Ask about quests in Booty Bay |
| --- | --- |
| ![Travel map showing two destinations from the docks](website/assets/menethil-travel.png) | ![Chat explaining which nearby quests fit the player's level](website/assets/booty-bay-chat.png) |

[See all screenshots](https://azerothaicompanion.com/#screenshots) · [Explore playstyles](https://azerothaicompanion.com/#playstyle) · [Read release notes](https://azerothaicompanion.com/#releases)

## First download

The first time you use a game, the companion downloads its maps and reference data from the public GitHub repository. Retail and Forever have separate caches under `Data/References`. You only need the data for the game you select. Choose **Skip** to continue with limited map features. Use **Help → About → External updates** to fetch missing data later.

Once downloaded, verified data works offline. On subsequent launches the companion checks for updates and keeps the previous data if an update fails.

## Update the companion

Start the portable **AzerothAICompanion.exe** normally. When a newer GitHub release is available, choose **Update and restart** or **Later**. The update also refreshes changed Collector files in the listed Retail and Forever folders. If the game is open, type `/ai update` in WoW chat. If the interface does not reload, use `/reload` or restart WoW. First-time Collector installation remains a separate choice.

Keep the executable in a writable folder and retain its original filename. Your settings, character data and game saves stay in place. If GitHub is unavailable, the companion opens as usual.

## Plan a session

1. **Choose your goals.** In **Character → Preferences**, describe what you want to achieve, what you enjoy and what you prefer to avoid. Try “I want to collect mounts. I love exploring, enjoy dungeons with friends and usually skip raids.” Review the goals and interests together. You can change an interest, adjust when it applies or remove it. **Balance** sets the priorities of your goals. Choose **Done** to save.
2. **Pick your next step.** Read **Your next adventure** and use the checklist to track what you finish. Choose **Why this plan** to see how the advice fits your goals.
3. **Find your way.** Check the map for destinations and travel connections. Open **View → POI layers** to choose which points of interest appear.
4. **Ask a follow-up.** In Chat, try “I have 20 minutes. Which of these steps is nearby?” Press **Enter** to send or **Ctrl+Enter** for a new line. Asking a question leaves your plan in place.

Choose a suggestion on the **Your next adventure** parchment, browse **Gameplay domains**, or select **Other** to write your own focus. To change direction, click your focus in the upper-right corner and choose **Reset focus**. The list returns on the parchment. Selecting a new focus updates your next steps while keeping your saved goals intact.

## Switch characters or games

Open **WoW → Settings…** to review the detected Forever and Retail folders, choose a saved context file per game or install and update each Collector independently. Select the default game and choose **Save settings**.

Log in with the next character and choose **Character → Add new character…**. Keep the game visible. If the Collector is missing for Retail or Forever, choose **Install addon** for the detected game and confirm the folder. Leave the dialog open, restart that game and log back in. Check the game, realm and character, choose **Continue** and finish with **Done**. Use the character selector to return to a saved profile.

## Move the visual stripe

Open **Settings → AddOns → AzerothAICompanion** in the game. Choose local export, display visibility, update rate and the original or automatic display. New characters start with a 2 px stripe on the left edge at offset 0. **Reset stripe** restores this placement. Existing characters keep their settings. Changes apply immediately to the current character.

**Refresh data** collects a new local snapshot. Choose **Reload UI** or type `/ai update` in WoW chat to reload the interface and save data to disk. **Print diagnostics** shows collector details in game chat.

Type `/ai` to open settings and `/ai help` for commands. Select Top, Bottom, Left or Right. Choose a height for horizontal stripes or a width for vertical stripes. One pixel uses the available edge, two use 960 pixels along it, and three use 640. Start offset moves the beginning up to 256 pixels along the edge. Short edges automatically use more rows or columns when needed. Keep the occupied area visible.

For uneven monitors, try `/ai compact` for a 640 × 3 stripe at the top left. Use `/ai legacy` for the original display. Unlock it, drag the handle and click to lock. Keep the 16-pixel locator at the top left visible after moving the display. Reset returns the original to its initial position and clears stripe adjustments. Use `/ai stripe` to resume edge mode. Both modes respect `/ai visual off` and `/ai fps:1` through `/ai fps:5`.

## Get help or share an idea

- [Help & Support](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/help-support) for setup and troubleshooting
- [Feature requests](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/feature-requests) to suggest and vote on improvements
- [Show & Tell](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/show-tell) to share tips and stories
- [Report a bug](https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=bug.yml) · [Follow progress](https://github.com/users/Zaleo80/projects/2)

Discussions and issues are public. Keep personal details, character names, game files, logs and chat history private.

For troubleshooting, select the affected character and open **Help → About → Anonymous support report**
soon after the problem occurs. Describe what you did, what you expected and what happened instead.
Review the summary, then copy it into a Help & Support discussion or attach the saved text file.
It includes versions, context availability, relative ages, scheduling state and up to 20 recent AI stages
for that character. Names, realms, identifiers, locations,
chat and raw logs stay local. Nothing is posted automatically. Your GitHub username is visible when you post.

## For developers

The [website source](website/) includes the screenshot gallery used in this README. See [website setup and deployment](docs/website.md) to preview changes locally.

[Fork the repository](https://github.com/Zaleo80/AzerothAICompanion/fork), clone your fork with Git LFS and [follow the pull request guide](CONTRIBUTING.md).
Run `./scripts/Test-Contributor.ps1` from PowerShell 7 on Windows. The public build and tests work without the private Intelligence engine.
For local integration work, [download the matching verified binary](CONTRIBUTING.md#optional-intelligence-binary) when available.

[Technical guides](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/technical-guides) · [Build and test](https://github.com/Zaleo80/AzerothAICompanion/discussions/3) · [Development discussions](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/development) · [License](LICENSE)
