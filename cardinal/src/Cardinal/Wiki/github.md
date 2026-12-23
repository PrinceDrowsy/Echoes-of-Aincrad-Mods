# Share your mod on GitHub

Made something with Cardinal? Please put it on GitHub too, not just on Nexus! (๑•̀ㅂ•́)و✧ It's free, it takes about ten minutes the first time, and you don't need to install anything or touch a command line.

## Why bother?

- **Other modders learn from you.** Lots of what this scene knows about the game came from reading each other's mods. When yours is open, the next person doesn't have to work it all out again.
- **People can help.** Someone who finds a bug can show you the fix instead of just reporting it.
- **Your mod outlives your PC.** A dead drive, a new computer, a break from modding: the repo still has every version.
- **It shows your work.** The history shows how your mod grew, change by change, which is lovely to look back on, and good proof that it's yours.

## What's a repo?

A repository, or repo for short, is a folder on GitHub that remembers every version of what's in it. Each time you upload changes, GitHub keeps the old version too, with a short note saying what changed. People can look at your files, download them, or suggest changes, and you decide what goes in.

## What goes in, and what never does

Put in what **you** made:

- your Cardinal project (the `.json` file Save project writes; it only holds your changes)
- your Lua scripts, if your mod has any
- art you made yourself: your own textures and meshes in your Seed project
- a README that says what the mod does and how to build it, and a LICENSE

Never put in:

- **the game's files**: anything you extracted or exported from Echoes of Aincrad. A mesh or texture you exported and then edited still started as the game's art, so leave it out and write in your README which game file to export to rebuild it.
- **built mods** (`.pak`, `.utoc`, `.ucas`): they carry the game's data inside. Builds go on Nexus, as always.
- **your game key or Cardinal's settings.** Nobody needs them, and they're yours.
- anything from someone else that their license doesn't let you share, such as a VRoid model marked for personal use.

## Making your first repo, click by click

1. Go to [github.com](https://github.com) and press **Sign up**. Pick a username you're happy to have on your mod pages.
2. Once you're signed in, press the **+** at the top right, then **New repository**.
3. Fill it in:
   - **Repository name:** something short, like `frost-mace`.
   - **Description:** one line about your mod.
   - Choose **Public**.
   - Turn on **Add README**.
   - Under **Add license**, pick **MIT License**. It says anyone may use and change your work as long as they keep your name on it. Cardinal uses it too.
4. Press **Create repository**.
5. On your new repo's page, press **Add file**, then **Upload files**.
6. Drag your mod's files and folders from Explorer into the page.
7. Under **Commit changes**, write a short note like `First version of the frost mace`, then press **Commit changes**.

That's it, you have a repo! (≧▽≦)

## Updating it

When you change your mod, upload the changed files the same way, with a note about what you changed ("Make the mace a bit colder"). GitHub keeps the old versions under **History**, so nothing is ever lost.

To edit your README, open it on GitHub, press the pencil, write, and commit.

## Linking it from Nexus

Copy your repo's address from the browser (it looks like `github.com/yourname/frost-mace`) and put it on your Nexus page, so players and modders can find the source. A line like "Source on GitHub" near the top is plenty.

## When you're ready for more

Uploading in the browser is all you ever need. If you'd like a tidier way later, [GitHub Desktop](https://desktop.github.com) is a free app that does the same with buttons, straight from a folder on your PC.
