# Plappy

A Dalamud plugin for partner animations. It finds the ones in your Penumbra mods, shows them in a library, and plays them on you and your partners at once: lined up and in time.

## Install

1. In Dalamud, open `/xlsettings`, go to **Experimental**, and add this under **Custom Plugin Repositories**:

   ```text
   https://raw.githubusercontent.com/link-0402/DalamudPlugins/main/repo.json
   ```

2. Save, then install **Plappy** from `/xlplugins`.
3. Open it with `/plappy`.

| Works with | For |
| --- | --- |
| [Penumbra](https://github.com/xivdev/Penumbra) | Required: your animation mods |
| [Slappy & Grabby](https://github.com/CandyAppleUwU/SlappyGrabby) 0.1.1874 or newer | Playing with others (you both need it), and DPS |
| Simple Heels | Lining up so that everyone sees it, and moving yourself |

## Features

- **Library:** moving previews, favorites, categories and search. Plappy guesses which files belong together; what it gets wrong you can set by hand.
- **With others:** pick an animation and the roles, and it starts for everyone at the same moment.
- **In GPose:** **Play here** adds the partners for you.
- **DPS:** an animation can start Slappy & Grabby's DPS and end it when it ends. Plappy picks who gives and who receives, or you set it under **Edit roles**.
- **Position:** move and turn your character with a gizmo, and save the spot with the animation.

## Playing with others

1. Connect to each other in Slappy, and stand within 4 m of each other.
2. Pick an animation, your role, and who takes the others.
3. Your partner is asked, unless their **Animation Sync** permission in Slappy already answers. A DPS is asked for separately.

If your partner doesn't have the mod, the sync plugin you both use sends them the animation; Plappy itself never sends a file. Moving stops the animation for everyone. Nothing plays in combat, in PvP, or while you're busy.

People around you see it too, through the same sync plugins. Without a chair or a bed for an animation that needs one, or without its emote unlocked, your character sits on the ground and the animation plays there.

## Commands

| Command | What it does |
| --- | --- |
| `/plappy` | Opens the library |
| `/plappy stop` | Ends what plays |
| `/plappy move` | Moves your character |
| `/plappy settings` | Opens the settings |

## Building

全新克隆并初始化子模块后，在项目根目录执行一次 `git -C LinkUi apply ../tools/LinkUi-zh.patch`，以汉化共享窗口菜单和搜索提示。

Build with `dotnet build Plappy/Plappy.csproj`. Tests: `dotnet run --project Plappy.Tests`.

## 发布汉化版

在 GitHub Actions 中选择 **Build and release Plappy**，点击 **Run workflow**。每次发布前更新 `Plappy/Plappy.csproj` 中的版本号和 `Plappy/Windows/Changelog.cs` 中的更新日志。

- 选择 `main` 发布正式版，标签为项目版本号。首次发布成功后，可在卫月中添加汉化版仓库 `https://raw.githubusercontent.com/wozaiha/Plappy/main/plogonmaster.json`。
- 选择其他分支发布预览版，标签为 `版本号-分支名`，测试下载链接写入该分支的 `plogonmaster.json`。
- 勾选清理选项会删除当前分支较旧的发布及对应标签，仅保留最近 5 个版本。默认不清理。

工作流会自动应用 LinkUi 汉化补丁、运行测试并上传 `Plappy.zip` 和 `latest.zip`。仍支持推送与版本号一致的 `v*` 标签发布，此方式不回写插件仓库清单。

## License

GPL-3.0. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for what it builds on.
