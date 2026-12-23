# Plappy

A Dalamud plugin for partner animations. It finds the ones in your Penumbra mods, shows them in a library, and plays them on you and your partners at once: lined up and in time.

## Library

- Reads your Penumbra mods and guesses which files belong together, whether a mod has its partner's animation in an option, in another pose, or in a second mod.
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

Whoever joins is moved onto their spot with Simple Heels, if it is installed, so everyone around sees it. Moving stops the animation for everyone.

## In GPose

**Play here** adds partners to GPose and plays the animation on all of you. The settings choose whether they look like you or your target, and which Glamourer design they wear.

## Commands

- `/plappy` opens the library.
- `/plappy stop` ends what plays.
- `/plappy settings` opens the settings.

## Building

Clone with submodules, then `dotnet build Plappy/Plappy.csproj`. The offline tests: `dotnet run --project Plappy.Tests`. With `--scan <mods folder>` they list what the library would find there, without changing anything.

## License

GPL-3.0. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for what it builds on.
