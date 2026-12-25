# AzerothAICompanion

*Your journey. Your goals. Your AI companion.*

AzerothAICompanion is a Windows companion for **WoW:Forever** and **World of Warcraft Retail**. Tell it how you like to play, then use the advice and map together to decide what to do next.

## The more you play, the better your companion gets.

Your companion remembers your goals and uses your progress to suggest what to do next. With automatic adaptation enabled, it can also adjust its advice to match how you play across sessions.

**[Website](https://azerothaicompanion.com/)** · **[How to get started](https://github.com/Zaleo80/AzerothAICompanion/discussions/2)** · [Community](https://github.com/Zaleo80/AzerothAICompanion/discussions) · [Announcements](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/announcements)

The starter guide walks you through downloading the app when available, signing in with ChatGPT, installing the add-on and setting up your first character.

**You need an OpenAI ChatGPT account to use AzerothAICompanion. A Free or Go account works, though less capable models may give less accurate advice.** If you play regularly, you'll probably reach the Free plan's usage limit within 30 days.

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

Start the portable **AzerothAICompanion.exe** normally. When a newer GitHub release is available, choose **Update and restart** or **Later**. The update also refreshes changed Collector files in the listed Retail and Forever folders. If the game is open, type `/acc update` or `/accupdate` in WoW chat. If neither command is available yet, restart WoW. First-time Collector installation remains a separate choice.

Keep the executable in a writable folder and retain its original filename. Your settings, character data and game saves stay in place. If GitHub is unavailable, the companion opens as usual.

## Plan a session

1. **Choose your goals.** In **Character → Preferences**, describe what you enjoy. Try “I want to explore new zones, keep up with crafting and avoid long trips.” Review the suggested goals, adjust their balance and choose **Done**.
2. **Pick your next step.** Read **Your next adventure** and use the checklist to track what you finish. Choose **Why this plan** to see how the advice fits your goals.
3. **Find your way.** Check the map for destinations and travel connections. Open **View → POI layers** to choose which points of interest appear.
4. **Ask a follow-up.** In Chat, try “I have 20 minutes. Which of these steps is nearby?” Press **Enter** to send or **Ctrl+Enter** for a new line. Asking a question leaves your plan in place.

## Switch characters or games

Log in with the next character and choose **Character → Add new character…**. Check the game, realm and character, then choose **Done**. Use the character selector to return to a saved profile. If you play both Retail and Forever, set up the collector separately for each game.

## Move the visual stripe

Open **Settings → AddOns → AzerothAICompanion** in the game. Choose local export, display visibility, update rate and the original or automatic display. Move the stripe with the position slider or choose **Unlock**, close Settings and drag the handle. Click the handle to lock it. **Reset stripe** restores automatic mode at the top. Changes apply immediately to the current character.

**Refresh data** collects a new local snapshot. Choose **Reload UI** or type `/acc update` or `/accupdate` in WoW chat to reload the interface and save data to disk. **Print diagnostics** shows collector details in game chat.

The collector draws one physical pixel row across the game window at the top by default. Type `/ai unlock`, drag the handle vertically, then type `/ai lock`. The stripe itself lets clicks through. Use `/ai bottom` or `/ai top` to snap to an edge. `/ai reset` restores the top position and automatic mode. Each character keeps its own position. These commands also accept `/aac`.

Keep the entire row visible. Windows looks for its marker along the left edge and reads the row locally. Below 1,773 physical pixels of game width the collector automatically uses the original top-left display. If colours, scaling or overlays interrupt reception, use `/ai legacy` to force that display. Use `/ai stripe` to return to automatic mode. Windows cannot tell the collector to switch. Both modes use the same `/ai fps:1` through `/ai fps:5` settings and respect `/ai visual off`.

## Get help or share an idea

- [Help & Support](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/help-support) for setup and troubleshooting
- [Feature requests](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/feature-requests) to suggest and vote on improvements
- [Show & Tell](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/show-tell) to share tips and stories
- [Report a bug](https://github.com/Zaleo80/AzerothAICompanion/issues/new?template=bug.yml) · [Follow progress](https://github.com/users/Zaleo80/projects/2)

Discussions and issues are public. Keep personal details, character names, game files, logs and chat history private.

## For developers

The [website source](website/) includes the screenshot gallery used in this README. See [website setup and deployment](docs/website.md) to preview changes locally.

[Fork the repository](https://github.com/Zaleo80/AzerothAICompanion/fork), clone your fork with Git LFS and [follow the pull request guide](CONTRIBUTING.md).
Run `./scripts/Test-Contributor.ps1` from PowerShell 7 on Windows. The public build and tests work without the private Intelligence engine.
For local integration work, [download the matching verified binary](CONTRIBUTING.md#optional-intelligence-binary) when available.

[Technical guides](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/technical-guides) · [Build and test](https://github.com/Zaleo80/AzerothAICompanion/discussions/3) · [Development discussions](https://github.com/Zaleo80/AzerothAICompanion/discussions/categories/development) · [License](LICENSE)
