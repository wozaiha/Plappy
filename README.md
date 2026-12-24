# Plappy

A Dalamud plugin for partner animations. It finds the ones in your Penumbra mods, shows them in a library, and plays them on you and your partners at once: lined up and in time.

## Install

Plappy needs [Penumbra](https://github.com/xivdev/Penumbra).

1. In Dalamud, open `/xlsettings`, go to **Experimental**, and add this under **Custom Plugin Repositories**:

   ```text
   https://raw.githubusercontent.com/link-0402/DalamudPlugins/main/repo.json
   ```

2. On the same page, tick **Get plugin testing builds** and save.
3. Install **Plappy** from `/xlplugins`.

## Library

- Reads your Penumbra mods and guesses which files belong together, whether a mod has its partner's animation in an option, in another pose, or in a second mod whose name differs only in the side (Top and Bottom, Giver and Receiver, and the like).
- Every animation has a preview: a moving wireframe made from the animation itself, a picture file of yours, or a picture Plappy takes in GPose.
- Favorites, your own categories, search, and a filter for how many people take part.
- What the guess got wrong can be set by hand: the mods, the animations, the options, the distance and the timing.

## Playing with others

You both need Plappy and [Slappy & Grabby](https://github.com/link-0402/SlappyGrabby), connected to each other in Slappy.

1. Pick an animation, your role, and who takes the others.
2. Slappy asks your partner, or answers for them, by its **Animation Sync** permission: Allow, Ask or Deny, for everyone and for each pair.
3. Each Plappy finds its file: in its own Penumbra mods, or among what your sync plugin already sent. If your partner has neither, your character loads their file for a moment, and the sync plugin you both use sends it to them like any other of your mods.
4. Once everyone is ready, it starts for all at the same moment.

Plappy itself never sends a file. It only tells the other side which animation it is (its name, a checksum, the roles) and when it starts.

Whoever joins is moved onto their spot with Simple Heels, if it is installed, so everyone around sees it. Stand within 4 m of each other to begin. Moving stops the animation for everyone.

An animation on an emote that plays once ends with it, or starts over if whoever began it has **Repeat emotes that play once** on in the settings. Nothing plays in combat, in PvP, or while your character is busy (a cutscene, crafting, fishing). You can open GPose while an animation plays, and it goes on.

### With a DPS

An animation can start Slappy & Grabby's DPS and end it when it ends. Plappy sees in the animation itself who gives, who receives and where: from what a posed shaft goes through, and without one from how the two bodies are to each other and move. The name only settles what that leaves open. In doubt it picks none, so cuddles stay cuddles.

The roles show what was picked before you play it, marked *automatic*. To change it, use **Edit roles** > **DPS** > **By hand**; by hand with none added, no DPS starts. **Pick the DPS automatically** in the settings turns it off for every animation. Nothing is picked while DPS is off in Slappy.

The clearest animations are those made for the IVCS skeleton. Plappy reads it from your mods, also when it isn't on for the body in question.

Agreeing to an animation is not agreeing to a DPS. Slappy asks for it separately, by its own DPS permission: your partner, and in a group both people it is between unless one of them started the animation. If either says no, the animation goes on without it.

## Moving yourself

**Move** (or `/plappy move`) puts arrows and a ring on your character: drag them to move and turn. It works through Simple Heels, so everyone who sees your offsets there sees this too, and only in a looping emote or while you sit or lie down. It also works with no animation playing.

**Save with this animation** keeps the position for the role you play, and puts you there again every time. There is one for when you play alone or start it, measured from where you stand, and one for when you join someone, measured from them. For the second, your partner's Plappy has to be a version that knows of it, or their screen shows you on the animation's own spot.

## In GPose

**Play here** adds partners to GPose and plays the animation on all of you, with its DPS if it has one. The settings choose whether they look like you or your target, and which Glamourer design they wear. Emotes that play once always start over here. Preview pictures are taken without the DPS.

## Commands

- `/plappy` opens the library.
- `/plappy stop` ends what plays.
- `/plappy settings` opens the settings.
- `/plappy move` opens the window that moves your character.

## Building

Clone with submodules, then `dotnet build Plappy/Plappy.csproj`. The offline tests: `dotnet run --project Plappy.Tests`. With `--scan <mods folder>` they list what the library would find there, without changing anything.

`python tools/record_start.py` records, through XIV Bridge, how a shared animation gets going on this PC: once when you ask and once when your partner does, with the time each step took. It only reads.

## License

GPL-3.0. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for what it builds on.
