# Infinity Deck Agent

A voice agent for Windows that lives in a small pill at the top of your screen. Talk or type to it, and it opens apps, finds files, runs commands, arranges windows and builds small projects. Claude does the thinking, through your own Claude Code login.

![The pill open, with reference pictures, and asking before it runs a command](docs/island.png)

## What it does

- **Listens and talks.** Press Ctrl+Shift+Space or click the pill. You can interrupt it by talking over it.
- **Works on your PC.** Apps, windows, files, web pages, PowerShell, winget, media, clicking and typing.
- **Takes pictures.** Point at the icon, then upload, paste or drop up to six reference pictures.
- **Asks when it's unsure.** Follow-up questions can be answered by voice, typing or a button.
- **Asks before risky things.** You choose Ask, Notify or Automatic for each kind of action.

## What you need

- Windows 10 or 11, 64-bit
- [Claude Code](https://claude.com/claude-code), installed and signed in. Your requests count towards your own plan or API use.
- Optional: VoiceStudio running locally on port 3900, for natural voices and better speech recognition. Without it, the agent uses the voice and speech recognition built into Windows, which are noticeably weaker.

## Build and run

There is nothing to install for building. It uses the C# compiler that comes with Windows.

```powershell
git clone https://github.com/hdsbvis/infinity-deck-agent
cd infinity-deck-agent
powershell -ExecutionPolicy Bypass -File build.ps1
& ".\Infinity Deck Agent.exe"
```

To stop everything at once, press Ctrl+Alt+Backspace. To close it, click **⋯** on the pill, then **Quit the agent**.

## Safety

This program can run commands and change files on your computer. Read this before you use it.

- Approvals are enforced in the code, not only in the AI's instructions. Everything starts on **Ask**.
- If you decline something, the rest of that task is refused too.
- Payments, system and security changes, and changes to the agent itself always need a real click, even on Automatic.
- It doesn't type into password boxes.
- Deleted files go to the Recycle Bin, and file changes made with its file tools can be undone. Changes made by a command can't.
- Text from websites, files and windows is marked as information, not instructions. That lowers the risk of prompt injection but can't rule it out, so be careful with Automatic.
- Commands are sorted by pattern matching. It can miss an unusual command, so read what you approve.

There is no warranty. See [LICENSE](LICENSE).

## Privacy

Your requests, the pictures you add, and whatever the agent reads for a task (files, web pages, window text, screenshots) go to Claude. Speech is recognised on your PC. The settings and a log of every action stay in `%LOCALAPPDATA%\NeuroTasks\agent`. The log includes what you said and which commands ran. Common key and password patterns are hidden in it, but not every secret can be recognised.

## Settings

Click **⋯**, then **Settings**. It opens a text file, and your changes apply when you save it.

| Setting | Values |
| --- | --- |
| `perm_commands`, `perm_files`, `perm_delete`, `perm_software`, `perm_send`, `perm_private`, `perm_open`, `perm_admin`, `perm_power` | `ask`, `notify`, `auto` |
| `model` | `claude-opus-5-6`, `claude-sonnet-5-6`, `claude-haiku-5-5` |
| `effort` | `low`, `medium`, `high` |
| `theme` | `auto`, `mint`, `pine`, `sky`, `night`, `rose`, `plum`, `sand` |
| `side`, `size`, `screen` | `left` `center` `right`, `0.8` to `1.5`, `follow` or `main` |
| `voice` | `win:` and the name of a Windows voice, or `vs:` and a VoiceStudio voice ID |
| `mute`, `speed`, `volume` | `0` or `1`, `0.6` to `1.8`, `0` to `100` |
| `language` | Such as `en` or `de`. Empty means any. |
| `talk`, `stop`, `key_type`, `key_mute` | Shortcuts such as `Ctrl+Shift+Space` |
| `interrupt` | `off`, `words` (only "stop"), `talk` |
| `voice_ok`, `followup`, `peek` | `1` or `0`: approve by voice, ask follow-up questions aloud, open the box when you point at the icon |
| `about` | Notes about you and how it should talk |

## The code

| File | What it holds |
| --- | --- |
| `src/Core.cs` | Settings, log, emergency stop, permissions, questions, undo |
| `src/Brain.cs` | The Claude connection, the prompt, shortcuts and start-up |
| `src/Tools.cs` | The tools Claude can use |
| `src/Apps.cs` | Finding and controlling apps and windows, mouse and keyboard |
| `src/Voice.cs` | Microphone, speaker, speech recognition and interrupting |
| `src/Island.cs` | The pill |
| `src/Pictures.cs` | Reference pictures |
| `src/Builder.cs`, `src/Decor.cs` | Parts that only switch on next to Infinity Deck |

The agent comes from Infinity Deck, a 3D task viewer that isn't part of this repository. Some internal names still say NeuroTasks, its earlier name.

Made with Claude. This is an independent project, not an Anthropic product.
