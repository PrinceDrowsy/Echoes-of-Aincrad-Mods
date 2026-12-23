using System.Globalization;
using System.IO;
using Cardinal.Hooks;
using Cardinal.Maps;
using Cardinal.Mods;
using Cardinal.Scripts;
using Cardinal.Seed;
using Cardinal.Skills;
using Cardinal.Tables;
using Cardinal.Text;
using UAssetAPI.Unversioned;

namespace Cardinal;

/// <summary>The command-line mode: the same readers, exporters and builder as the window, minus the pretty buttons.</summary>
static class Cli
{
    const int Ok = 0, Usage = 1, Setup = 2, ReadFailed = 3, WriteFailed = 4, Found = 5;

    static readonly string Help = $"""
        Cardinal {Diagnostics.Version} - reads Echoes of Aincrad's game files and builds data, text and new-item mods. Run with no arguments for the window.

        Commands:
          setup [--paks DIR] [--key HEX] [--usmap FILE] [--oodle FILE] [--unreal DIR] [--blender FILE] [--download-oodle]
                Saves settings for later runs and reports anything still missing.
          diagnostics              Setup, game version and installed mods for a bug report. Never shows the key.
          list tables              Every table: id, row source, and "editable" or "read-only".
          list floors              Floors with a World Partition map.
          list layers FLOOR        A floor's data layers: name, parent, developer, cell count.
          list cultures            Languages the game has text for: code, name, number of lines.
          find steps WORDS... [--real-names]
                Steps of the game's scripts where every word appears, in what the step does, its kind, settings or
                id, or a line of its cutscene's dialogue: script, step number, kind, what happens. Names the story
                view would hide until the subtitles say them aren't found unless --real-names is given.
          find hooks WORDS... [--kind KIND] [--headers DIR]
                Functions, events and delegates in the game's code where every word appears in the name, class,
                module or signature: kind, the path UE4SS's RegisterHook takes, and the signature. KIND is one of
                function, getter, event, command, server, client, multicast, delegate or dispatcher. Events and
                network calls always fire a hook, native commands when run from the console, and native plain
                functions only when Blueprints call them. Blueprint functions, the paths starting /Game/, always fire.
                Native code comes from the header dump Cardinal Mappings writes next to UE4SS with HOOKS on, or
                the one in DIR; Blueprints come from the game's files.
          find handlers DELEGATE [--headers DIR]
                Functions whose parameters match a delegate's or dispatcher's, type for type, so they are very
                likely what runs when it fires, its own Blueprint or module first. DELEGATE is a name, or the path
                find hooks prints when the name means several. A hint, not proof: nothing says who listens to what.
          wiki [PAGE | WORDS...] [--spoilers]
                Cardinal's wiki, as the Wiki tab has it: guides, the frameworks, and canon lore from the Sword Art
                Online novels, quoted in Japanese with English. With no words it lists the pages: name, section,
                title. With a page's name, as in wiki lore-time, it prints that page whole as Markdown, spoilers
                marked ::: spoiler. Any other words list the pages where every word appears, with the line that
                matched; --spoilers searches inside spoilers too. Needs no game files.
          barks [WORDS...] [--player]
                The game's barks: each character's short voiced lines, four words at most, to voice a new line with
                (new line --voice KEY). One per line: voice (the NPC number whose actor recorded it), speaker, mood,
                key, words. Only barks where every word appears in those, as in barks 2004 or barks Iori agreeing.
          voice get KEY --out DIR
                The recordings behind a voiced line of text, such as Main_gev_07_01_02_00805, decoded to WAV in DIR
                as KEY_en.wav, KEY_ja.wav and so on: language, Wwise media ID, file. Needs vgmstream beside Cardinal.exe.
          voice splice OUT.wav PART PART...
                Joins pieces of voiced lines into one WAV. A PART is KEY:LANGUAGE:START-END in seconds, such as
                Main_gev_07_01_02_00805:en:0.00-1.20, or pause:MS for a pause in the speaker's own room tone.
                Pieces are levelled to each other and each join is lined up and crossfaded; pitch is left alone.
          used-by TABLE ROW
          used-by VALUE
                Every table row and script step that refers to a row, or to a value such as a text key, a character's
                ID or an asset path: place, row or step number, field, and the row's name or the step's kind. Items
                are found by their category and ID, the way shops, drops, recipes and quests store them.
          snapshot --out FILE
                Saves every table value and line of text in the unmodded game, with its Steam build, so changes can
                compare it with the game after an update. Take one before the game updates. With --with-mods it
                saves the game as installed mods change it.
          changes OLD [NEW]
                Everything that differs between snapshot OLD and snapshot NEW, or the game as it is now. With
                --with-mods that's the game as installed mods change it, so OLD taken without them shows what the
                mods change. Each line:
                in (Table or Text), table or language, row or namespace, field or key, and the old and new value,
                or "added" or "removed". Line breaks in text show as \n.
          export tables --out DIR [--only ID[,ID...]]
                JSON and CSV per table in DIR/Group/, plus DIR/tables.json.
          export map FLOOR|all --out DIR
                DIR/FLOOR.json, FLOOR-cells.csv and FLOOR-markers.csv.
          export skills --out DIR [--only ID[,ID...]]
                DIR/WEAPON/ID.json per hero action in the game's DT_SkillAnims tables, from normal attacks and
                parry slashes to sword skills, such as Rapier/Linear.json, plus DIR/skills.json. For each male and
                female montage: its windows (hit, input, invincible, forced-motion, rumble) in montage seconds with
                the game's own settings, and the weapon grip's position and rotation 60 times a second, relative
                to the character's mesh. ID is the end of the action's tag, such as Linear or FromParry, or the
                whole tag.
                Needs CUE4Parse-Natives.dll beside Cardinal.exe to decode the animation.
          vrm info FILE
                What a VRoid or other VRM model's license allows: whether a mod built from it may be shared, or only
                kept for your own use, what to confirm first and whom to credit, then its parts (hair, clothes, face,
                body), going by VRoid's material names. Needs no game files.
          vrm hair MODEL.vrm SEED --as MESH [--like HAIR] [--personal]
                Turns the model's hair into a new hairstyle in the Seed project SEED, as MESH, such as SK_CHR_HG001902:
                fitted onto the game's head in Blender and wearing HAIR's look (SK_CHR_HG001001 unless given), with a
                preview picture in the project's Exports. Only models whose license allows sharing a changed copy,
                unless --personal builds one for your own use. Needs Blender 4.2 or newer (setup --blender).
          export mesh MESH --out DIR
                DIR/MESH.glb: a character mesh from the game, such as SK_CHR_HG001001 (a hairstyle), with the game's
                own skeleton, weights, vertex colours, UV sets and shape keys, to reshape in Blender and build back
                with The Seed.
          set PROJECT TABLE ROW FIELD VALUE
                Checks one change against the game and saves it in the mod project (made if missing).
                Setting a field back to its original value removes the change.
          entry PROJECT TABLE ROW LIST [--from N] [--set FIELD=VALUE[,FIELD=VALUE...]]
                Adds an entry to the end of LIST in a row, such as a drop: a copy of entry N (the last one
                without --from) with the --set fields changed, by their paths inside the entry. LIST is the
                list's path in the row, as in ItemLotParams or RewardParams[1].RewardLotParams.
          rule PROJECT TABLE FIELD CHANGE [--where FIELD=VALUE[,FIELD=VALUE...]]
                Changes FIELD in every row of TABLE, or only the rows with those values, with one rule kept in the
                project: x1.2 multiplies, +5 or -5 adds, -20% scales by a percentage, =3 sets a value, and off
                removes the rule. It reapplies to the game as it is at each build, so it also reaches rows an
                update adds. Rows the project edits by hand keep those edits; whole numbers stay whole.
          text get CULTURE KEY
                Every line with that key in that language: namespace, key, text.
          text set PROJECT CULTURE NAMESPACE KEY TEXT
                Changes one line of text in the mod project (made if missing). The game's own text removes the change.
                For a key the project adds, sets that language's line; empty text makes the language show the English.
          new item PROJECT --from ROW --name TEXT --description TEXT [--named AUTHOR.MOD:ITEM | --id ID] [--category TABLE] [--own-mesh]
                Adds an item that starts as a copy of item ROW, with its own ID (the next free one if left out)
                and its own English name and description. --category is the item table, such as Items/UseItem,
                needed when ROW is an ID in more than one of them. A weapon or shield shows ROW's model unless
                --own-mesh points it at a mesh named for the new ID, such as SK_ITM_WH004038, for the mod to ship.
                An outfit gets an outfit set of its own, numbered as set × 1000 + 1; with --own-mesh it wears meshes
                named for its set, such as SK_CHR_UM031001 and SK_CHR_UF031001, which The Seed makes.
                --named gives it a name instead of an ID, such as someone.frost:mace: Patch gives it a number on each
                player's PC, the same on every PC with the same mods, that no other mod or game update can take.
          new town PROJECT --from ROW --name TEXT [--id ID]
                Adds a town that starts as a copy of DT_TownList row ROW, with its own town ID (the next free one
                if left out) and English name, and a copy of that town's Town_ asset.
          new part PROJECT --kind KIND --from ID [--id ID] [--own-mesh]
                Adds a character creator option of KIND (pupil, eyebrow, eyeline, nose, jaw or hair) that starts as
                a copy of part ID, with its own ID (the next free one if left out), rows for its tile and its mesh
                in the kind's mesh list. The mesh is a copy of the starting part's, or, with --own-mesh, one the
                mod ships itself under the part's name, such as a hairstyle built with The Seed. A hair's ID stays in
                its style: --from 1001 gives 1002, whose mesh is SK_CHR_HG001002.
          new line PROJECT --script SCRIPT (--after STEP | --before STEP) --text TEXT (--voice KEY | --silent) [--camera] [--if NAME=PICK] [--on DAYS]
                Adds a line of dialogue to SCRIPT (its name, or folder and name as find steps prints them), said
                by the speaker of the line at STEP (a step number or id), right after it or right before it.
                Before keeps the scene's own camera and reactions between two lines in one piece. STEP can also
                be a line added before, to write several in a row. The text takes the speaker's label, as in
                "Iori: ", unless it starts with one of its own. --voice plays the recording of the voiced line
                KEY, a bark from barks, on the speaker as the line appears, with its lip sync; a line without one
                needs --silent, so none goes silent by accident. The text stays up for the game's reading time
                either way. --camera cuts to the speaker first, copying one of the scene's own shots of them.
                --if says the line only if the player picked option PICK (counting from 1) of a choice that
                remembered its pick as NAME, in this scene or an earlier one; otherwise the scene goes on without it.
                --on says it only on those days of the Aincrad Calendar: a holiday (christmasEve, newYear,
                linkStart, gameCleared), a date as month-day (12-24), a few days from one (12-30+4) or a weekday
                (saturday). Players without the calendar never hear it.
          new choice PROJECT --script SCRIPT --after STEP --options "A|B[|C|D]" [--responses "R1|R2..." --voices "KEY|silent..."] [--said "KIND|..."] [--gestures "nod|shake..."] [--remember NAME]
                Adds dialogue options for the player right after the line at STEP: two to four, split by |. With
                --responses, the line's speaker says one back to each option, voiced by the bark at the same place in
                --voices or silent on purpose; every branch then goes on to where the scene went. Add more lines to
                a branch after its response with new line. --said gives options a player bark (barks --player lists
                the kinds, empty for none), said in the voice each player picked in the creator. Each option plays
                the way the game's own choices do: the camera finds the player, they say the option as a line of
                their own (with a nod or a shake of the head from --gestures), and the camera goes back for the response.
                --remember keeps the pick under NAME (letters, digits, underscores) for new line --if, for as long as
                the save lives, the way the game keeps its own story flags.
          new npc PROJECT --from NPC --at "X Y Z" [--name NAME] [--script SCRIPT | --gives QUEST] [--turn DEGREES] [--id ID]
                Adds an NPC who looks like NPC (an ID, as in 2004) and stands in the same town at X Y Z (or "here",
                where you last pressed Ctrl+F7 in game with Cardinal Mappings installed), facing
                DEGREES (or the way NPC faces), with its own ID from 90000 (the next free one if left out).
                Talking to it plays its own conversation, through a side story with its ID that Cardinal's Errand
                starts: a short starter with two lines of its own, or a copy of SCRIPT with the NPC as its speaker.
                Either way its lines read its own talk data, where new line puts more. --gives makes it the giver of
                QUEST, one of the project's new quests: it talks the way the giver of the quest QUEST copies does, from
                the offer to the thanks, through a side story of its own, in words of its own (the giver's to start
                from), and finishing the quest moves its story on. --name puts NAME at the start of the NPC's own
                lines, the way subtitles name who talks, in place of the label they had.
          asset show ASSET
                Every value inside one of the game's assets, a /Game path, one per line: the path asset set takes
                and its value, then the plain fields it leaves at the game's default, marked (default). For a
                Blueprint, such as a potion's effect GE_Item_U_00001, its defaults.
          asset set PROJECT ASSET FIELD VALUE
                Changes one value inside the asset, as asset show lists it, beyond what tables and scripts reach: a
                potion's heal, a buff's length. A field the game leaves at its default can be set too. Two mods
                setting different fields of one asset merge; the same field set two ways is a clash.
          new quest PROJECT --from QUEST --name NAME [--description TEXT] [--id ID]
                Adds a side quest that starts as a copy of side quest QUEST (a number, as in 20020): its place,
                enemies, goal and rewards, running its own copy of the story. It gets the next free number from
                20900 (or ID, which must start with 2 and be free), and NAME and TEXT as its name and description.
                Change what it asks with asset set, and hand it out with new npc --gives.
          npc look PROJECT ID [FIELD=VALUE...]
                The look of the project's NPC ID, one field per line, or changes to it: Kind (which picks the
                animations), the meshes (HeadMesh, HeadGearMesh for hair, HeadDressMesh for a hat or ornament,
                BodyMesh, GlovesMesh, LowerMesh; a path or just a name like SK_CHR_HJ019, empty for none), face
                parts by number (Pupil, Eyebrows, Eyeline, Nose), body sliders and MeshScale, and colours in hex
                (CustomColorHairR=2C231E, with an alpha after it if wanted). The first mesh change gives the NPC
                parts of its own, so the NPC it copied keeps its look.
          npc choices FIELD
                What a look field can be: every mesh for a mesh slot, the part numbers for a face part, or the kinds.
          new asset PROJECT FROM PACKAGE
                Adds a copy of the game asset FROM as the new asset PACKAGE, both /Game paths, such as
                /Game/ROD/DataAssets/Town/Town_004 and /Game/ROD/DataAssets/Town/Town_011.
          text export CULTURE --out FILE [--project PROJECT]
                CSV of every line in that language next to its English, with the project's changes applied.
          text import CULTURE FILE PROJECT
                Reads a translated CSV from text export back into the project, and lists lines that don't
                exist in the game or whose English changed since the export.
          import table TABLE FILE PROJECT
                Reads a table's CSV from export tables back into the project: every value that differs from the
                game becomes a change, as set would make it. Lists rows and columns the game doesn't have, and
                values that can't be set. Text columns are left out; change text with text set or text import.
          import mod FOLDER PROJECT [--base SNAPSHOT]
                Turns a mod made with any tool, the .pak, .utoc and .ucas files in FOLDER, into a new project: every
                table value, row, list entry and line of text it changes becomes a change, so it can be merged and
                rebuilt after game updates. Lists what can't become a change, the game files it replaces whole,
                and how many files of its own it has, which stay with the mod: keep it installed for those.
                A mod made for an older game version is compared with a snapshot of that version, so values it only
                kept from there give way to the update's: SNAPSHOT (a file, or a version Cardinal saved one of, as
                in "Steam build 25189403"), or the version a Cardinal build is stamped with when there's a snapshot.
          clean PROJECT
                Removes changes that set a value or line of text to what the unmodded game already has, as a game
                update or an import can leave behind, and lists them. They change nothing, but each still puts its
                game file in the mod, where it can clash with other mods.
          check PROJECT
                Re-checks every change against the current game, for example after a game update.
          build PROJECT --out DIR
          build PROJECT --install [--force]
                Builds the project into NAME_PRIORITY_P.utoc and .ucas for value changes and NAME_PRIORITY_P.pak,
                which holds changed text, in DIR or straight into Paks\~mods. --force replaces an earlier build there.
                Installing a project with new assets also updates the registry patch.
          merge PROJECT PROJECT... --out DIR
          merge PROJECT PROJECT... --install [--force] [--remove-single-builds]
                Combines the projects into one {ModMerge.Name}_{ModProject.MergedPriority}_P patch. Where two change the
                value or line of text, the one listed later wins. --remove-single-builds deletes their own builds from ~mods.
          seed new FOLDER
                Makes a Seed project in FOLDER: Cardinal's Unreal Engine 5.3 project for the game's textures and
                character meshes. Put each image in its Textures folder at the path of the texture it replaces, such
                as Textures/ROD/DataAssets/Items/Textures/T_Item_M1.png, and each .glb (from export mesh, reshaped)
                in its Meshes folder at the path of the mesh it becomes, such as
                Meshes/ROD/CHR/Humans/HeadGear/HG001901/SK_CHR_HG001901.glb for a new hairstyle.
          seed build FOLDER --out DIR
          seed build FOLDER --install [--force]
                Imports the project's images with each original texture's settings and its meshes onto the game's
                skeleton, with the materials and physics of the game mesh each was made from, cooks them with Unreal
                Engine 5.3 and packs them into a mod named after FOLDER. Needs the free Unreal Engine 5.3 from the
                Epic Games launcher; set its folder with setup --unreal if Cardinal doesn't find it.
          conflicts
                Lists files that more than one installed mod replaces, and which copy the game loads.
          patch
                Rebuilds {RegistryPatch.FileName}.pak from every installed mod's new assets, so the game finds all
                of them. Run it after installing or removing mods that add assets.

        --paks, --key, --usmap and --oodle also work on any command, for that run only.
        --with-mods reads the game as installed mods change it (Paks\~mods) instead of unmodded.
        set, rule, text set, text import, import table, new item, new town, new part, new line, new npc, new quest, npc look, asset set, new asset, clean, check, build and merge always work from the unmodded game.

        Exit codes: 0 ok, 1 bad arguments or a change that can't be made, 2 setup missing or wrong,
        3 a game file couldn't be read, 4 writing failed or a build is already installed,
        5 check, conflicts or patch found something to look at.
        """;

    public static int Run(string[] args)
    {
        try
        {
            var options = Options.Parse(args);
            var w = options.Words;
            string Word(int i) => w[i].ToLowerInvariant();
            return w.Count switch
            {
                0 => Print(Help),
                1 when Word(0) == "help" => Print(Help),
                1 when Word(0) == "setup" => RunSetup(options),
                1 when Word(0) == "diagnostics" => Print(Diagnostics.Report(options.Apply(Settings.Load()))),
                1 when Word(0) == "conflicts" => ListConflicts(options),
                2 when Word(0) == "list" && Word(1) == "tables" => WithGame(options, (game, _) => ListTables(game)),
                2 when Word(0) == "list" && Word(1) == "floors" => WithGame(options, (game, _) => Lines(FloorMap.Floors(game))),
                3 when Word(0) == "list" && Word(1) == "layers" => WithGame(options, (game, _) => ListLayers(game, w[2])),
                2 when Word(0) == "list" && Word(1) == "cultures" => WithGame(options, (game, _) => ListCultures(game)),
                >= 3 when Word(0) == "find" && Word(1) == "hooks" => WithGame(options, (game, settings) => FindHooks(Hooks(game, settings, options), options, string.Join(' ', w.Skip(2)))),
                3 when Word(0) == "find" && Word(1) == "handlers" => WithGame(options, (game, settings) => FindHandlers(Hooks(game, settings, options), w[2])),
                >= 3 when Word(0) == "find" && Word(1) == "steps" => WithGame(options, (game, _) => FindSteps(game, string.Join(' ', w.Skip(2)), options.Has("real-names"))),
                4 when Word(0) == "text" && Word(1) == "get" => WithGame(options, (game, _) => GetText(game, w[2], w[3])),
                7 when Word(0) == "text" && Word(1) == "set" => WithUnmoddedGame(options, (game, _) => SetText(game, w[2], w[3], w[4], w[5], w[6])),
                3 when Word(0) == "text" && Word(1) == "export" => WithGame(options, (game, _) => ExportText(game, w[2], options)),
                5 when Word(0) == "text" && Word(1) == "import" => WithUnmoddedGame(options, (game, _) => ImportText(game, w[2], w[3], w[4])),
                4 when Word(0) == "import" && Word(1) == "mod" => options.Has("with-mods")
                    ? Fail(Usage, "This command always works from the unmodded game, so it can't take --with-mods.")
                    : Guarded(() => ImportMod(options.Apply(Settings.Load()), w[2], w[3], options.Value("base"))),
                5 when Word(0) == "import" && Word(1) == "table" => WithUnmoddedGame(options, (game, settings) => ImportTable(game, settings, w[2], w[3], w[4])),
                >= 4 when Word(0) == "voice" && Word(1) == "splice" => WithGame(options, (game, settings) => SpliceVoice(game, settings, w[2], w.Skip(3).ToList())),
                >= 1 when Word(0) == "wiki" => ShowWiki(w.Skip(1).ToList(), options.Has("spoilers")),
                >= 1 when Word(0) == "barks" => WithGame(options, (game, settings) => ListBarks(game, settings, w.Skip(1).ToList(), options.Has("player"))),
                3 when Word(0) == "voice" && Word(1) == "get" => WithGame(options, (game, settings) => GetVoice(game, settings, w[2], options.Required("out"))),
                2 when Word(0) == "used-by" => WithGame(options, (game, _) => FindUses(game, null, w[1])),
                3 when Word(0) == "used-by" => WithGame(options, (game, _) => FindUses(game, w[1], w[2])),
                1 when Word(0) == "snapshot" => WithGame(options, (game, settings) => TakeSnapshot(game, settings, options.Required("out"), options.Has("with-mods"))),
                2 when Word(0) == "changes" => WithGame(options, (game, settings) => ListChanges(Snapshot.Load(w[1]), Snapshot.Take(game, settings, options.Has("with-mods")))),
                3 when Word(0) == "changes" => Guarded(() => ListChanges(Snapshot.Load(w[1]), Snapshot.Load(w[2]))),
                2 when Word(0) == "export" && Word(1) == "tables" => WithGame(options, (game, _) => ExportTables(game, options)),
                3 when Word(0) == "export" && Word(1) == "map" => WithGame(options, (game, _) => ExportMap(game, w[2], options)),
                2 when Word(0) == "export" && Word(1) == "skills" => WithGame(options, (game, _) => ExportSkills(game, options)),
                3 when Word(0) == "vrm" && Word(1) == "info" => Guarded(() => VrmInfo(w[2])),
                4 when Word(0) == "vrm" && Word(1) == "hair" => WithUnmoddedGame(options, (game, settings) =>
                    Lines(Seed.VrmHair.Make(game, settings, w[2], w[3], options.Required("as"), options.Value("like") ?? "SK_CHR_HG001001", options.Has("personal")))),
                3 when Word(0) == "export" && Word(1) == "mesh" => WithGame(options, (game, _) => Print(Seed.Glb.Export(game, w[2], options.Required("out")))),
                3 when Word(0) == "new" && Word(1) == "item" => WithUnmoddedGame(options, (game, settings) => NewItem(game, settings, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "town" => WithUnmoddedGame(options, (game, settings) => NewTown(game, settings, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "part" => WithUnmoddedGame(options, (game, settings) => NewPart(game, settings, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "line" => WithUnmoddedGame(options, (game, _) => NewLine(game, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "npc" => WithUnmoddedGame(options, (game, settings) => NewNpc(game, settings, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "choice" => WithUnmoddedGame(options, (game, _) => NewChoice(game, w[2], options)),
                3 when Word(0) == "new" && Word(1) == "quest" => WithUnmoddedGame(options, (game, settings) => NewQuest(game, settings, w[2], options)),
                3 when Word(0) == "asset" && Word(1) == "show" => WithUnmoddedGame(options, (game, settings) => ShowAsset(game, settings, w[2])),
                6 when Word(0) == "asset" && Word(1) == "set" => WithUnmoddedGame(options, (game, settings) => SetField(game, settings, w[2], w[3], w[4], w[5])),
                >= 4 when Word(0) == "npc" && Word(1) == "look" => WithUnmoddedGame(options, (game, settings) => Look(game, settings, w[2], w[3], w.Skip(4).ToList())),
                3 when Word(0) == "npc" && Word(1) == "choices" => WithUnmoddedGame(options, (game, settings) => Lines(NpcLook.Choices(game, settings, w[2]))),
                5 when Word(0) == "new" && Word(1) == "asset" => WithUnmoddedGame(options, (game, settings) => NewAsset(game, settings, w[2], w[3], w[4])),
                3 when Word(0) == "seed" && Word(1) == "new" => Guarded(() => NewSeed(w[2])),
                3 when Word(0) == "seed" && Word(1) == "build" => WithUnmoddedGame(options, (game, settings) => BuildSeed(game, settings, w[2], options)),
                1 when Word(0) == "patch" => Guarded(() => Patch(options.Apply(Settings.Load()))),
                5 when Word(0) == "entry" => WithUnmoddedGame(options, (game, settings) => AddEntry(game, settings, w[1], w[2], w[3], w[4], options.Value("from"), options.Value("set"))),
                5 when Word(0) == "rule" => WithUnmoddedGame(options, (game, settings) => SetRule(game, settings, w[1], w[2], w[3], w[4], options.Value("where"))),
                6 when Word(0) == "set" => WithUnmoddedGame(options, (game, settings) => SetValue(game, settings, w[1], w[2], w[3], w[4], w[5])),
                2 when Word(0) == "clean" => WithUnmoddedGame(options, (game, _) => Clean(game, w[1])),
                2 when Word(0) == "check" => WithUnmoddedGame(options, (game, settings) => Check(game, settings, w[1])),
                2 when Word(0) == "build" => WithUnmoddedGame(options, (game, settings) => Build(game, settings, w[1], options)),
                >= 3 when Word(0) == "merge" => WithUnmoddedGame(options, (game, settings) => Merge(game, settings, w.Skip(1).ToList(), options)),
                _ => Fail(Usage, "Unknown command. Run Cardinal help for the list."),
            };
        }
        catch (ArgumentException e)
        {
            return Fail(Usage, e.Message);
        }
    }

    static int RunSetup(Options options)
    {
        var settings = options.Apply(Settings.Load());
        if (options.Has("download-oodle"))
            settings.OodleFile = Settings.DownloadOodle().GetAwaiter().GetResult();
        settings.Save();
        var problems = settings.Problems().ToList();
        Console.WriteLine($"Settings saved to {Settings.Folder}");
        problems.ForEach(p => Console.Error.WriteLine(p));
        return problems.Count == 0 ? Ok : Setup;
    }

    static int WithGame(Options options, Func<Game, Settings, int> command)
    {
        var settings = options.Apply(Settings.Load());
        Game game;
        try
        {
            game = Game.Open(settings, options.Has("with-mods"));
        }
        catch (Exception e)
        {
            return Fail(Setup, e.Message);
        }
        using (game)
            return Guarded(() => command(game, settings));
    }

    static int WithUnmoddedGame(Options options, Func<Game, Settings, int> command) =>
        options.Has("with-mods")
            ? Fail(Usage, "This command always works from the unmodded game, so it can't take --with-mods.")
            : WithGame(options, command);

    static int Guarded(Func<int> command)
    {
        try
        {
            return command();
        }
        catch (Exception e) when (e is ArgumentException or EditException)
        {
            return Fail(Usage, e.Message);
        }
        catch (SetupException e)
        {
            return Fail(Setup, e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return Fail(WriteFailed, e.Message);
        }
        catch (Exception e)
        {
            return Fail(ReadFailed, e.Message);
        }
    }

    static int ListTables(Game game) =>
        Lines(TableCatalog.Discover(game).Select(s => $"{s.Id}\t{s.Source}\t{(s.Target is null ? "read-only" : "editable")}"));

    static int ListLayers(Game game, string floor) =>
        Lines(FloorMap.Load(game, floor).Layers.Select(l => $"{l.Name}\t{l.Parent}\t{(l.Developer ? "developer" : "world")}\t{l.CellCount}"));

    static int ExportTables(Game game, Options options)
    {
        var sources = TableCatalog.Discover(game);
        if (options.Value("only") is { } only)
        {
            var wanted = only.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var unknown = wanted.Except(sources.Select(s => s.Id), StringComparer.OrdinalIgnoreCase).ToList();
            if (unknown.Count > 0)
                throw new ArgumentException($"No table named {string.Join(", ", unknown)}. Run Cardinal list tables.");
            sources = sources.Where(s => wanted.Contains(s.Id)).ToList();
        }
        var results = Export.Tables(game, sources, options.Required("out"));
        foreach (var failed in results.Where(r => r.Error is not null))
            Console.Error.WriteLine($"{failed.Id}: {failed.Error}");
        Console.WriteLine($"Exported {results.Count(r => r.Error is null)} of {results.Count} tables to {options.Required("out")}");
        return results.Any(r => r.Error is not null) ? ReadFailed : Ok;
    }

    static int ExportSkills(Game game, Options options)
    {
        var wanted = options.Value("only")?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var results = Export.Skills(game, row => wanted is null || wanted.Contains(row.Id) || wanted.Contains(row.Tag), options.Required("out"));
        if (results.Count == 0)
            throw new ArgumentException($"No action named {options.Value("only")}. IDs are the end of the action's tag, such as Linear or FromParry, and the whole tag works too.");
        foreach (var failed in results.Where(r => r.Error is not null))
            Console.Error.WriteLine($"{failed.Weapon}/{failed.Id}: {failed.Error}");
        if (results.Sum(r => r.Missing) is var missing and > 0)
            Console.Error.WriteLine($"{missing} montages the tables name aren't in this copy of the game, likely DLC; each action lists its own as missing.");
        Console.WriteLine($"Exported {results.Count(r => r.Error is null)} of {results.Count} actions to {options.Required("out")}");
        return results.Any(r => r.Error is not null) ? ReadFailed : Ok;
    }

    static int ExportMap(Game game, string floor, Options options)
    {
        IReadOnlyList<string> floors = floor.Equals("all", StringComparison.OrdinalIgnoreCase) ? FloorMap.Floors(game) : [floor];
        foreach (var id in floors)
        {
            var map = Export.Floor(game, id, options.Required("out"));
            Console.WriteLine($"{map.Id}: {map.Cells.Count} cells, {map.Layers.Count} layers");
        }
        return Ok;
    }

    static int ListCultures(Game game) =>
        Lines(GameText.Cultures(game).Select(c => $"{c}\t{GameText.Name(c)}\t{GameText.Load(game, c).Count}"));

    static int FindSteps(Game game, string query, bool names)
    {
        var index = ScriptIndex.Build(game, StepText.For(game, game.Language), Script.List(game));
        return Lines(index.Find(query, names).Select(s => s.Id.Length > 0
            ? $"{s.Source.Folder}/{s.Source.Name}	{s.Number}	{s.Kind}	{s.Text(names)}"
            : $"{s.Source.Folder}/{s.Source.Name}	line	{s.TextKey}	{s.Text(names)}"));
    }

    static HookIndex Hooks(Game game, Settings settings, Options options)
    {
        var folder = options.Value("headers") ?? HookIndex.Find(settings.PaksFolder);
        if (folder is null)
            Console.Error.WriteLine("There's no header dump next to UE4SS, so only Blueprints are searched. For native code too, set HOOKS = true in Cardinal Mappings' config.lua and start the game once, or give one with --headers.");
        return HookIndex.Load(folder, game);
    }

    static int FindHooks(HookIndex hooks, Options options, string query)
    {
        HookKind? kind = null;
        if (options.Value("kind") is { } name)
            kind = Enum.GetValues<HookKind>().Cast<HookKind?>().FirstOrDefault(k => k.ToString()!.Equals(name, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"There's no hook kind called {name}.");
        return Lines(hooks.Find(query, kind).Select(h => $"{h.KindName}\t{h.Path}\t{h.Signature}"));
    }

    static int FindHandlers(HookIndex hooks, string name)
    {
        var handlers = hooks.Handlers(name);
        return handlers.Count == 0
            ? Print($"No function takes the same parameters as {name}.")
            : Lines(handlers.Select(h => $"{h.KindName}\t{h.Path}\t{h.Signature}"));
    }

    // The same pages and the same Find as the Wiki tab, so whoever reads them here, a modder or their assistant, gets
    // the canon with its sources instead of whatever a fan wiki guessed.
    static int ShowWiki(List<string> words, bool spoilers)
    {
        if (words.Count == 0)
            return Lines(Wiki.Pages.Select(p => $"{p.Name}\t{p.Section}\t{p.Title}"));
        if (words.Count == 1 && Wiki.Pages.FirstOrDefault(p => p.Name.Equals(words[0], StringComparison.OrdinalIgnoreCase)) is { } page)
            return Print(page.Text.TrimEnd());
        var hits = Wiki.Find(string.Join(' ', words), spoilers).ToList();
        foreach (var hit in hits)
            Console.WriteLine($"{hit.Page.Name}\t{hit.Page.Title}\t{hit.Snippet}");
        Console.WriteLine(hits.Count switch
        {
            0 => "No page has all of those words.",
            1 => "1 page. wiki NAME prints it.",
            var n => $"{n} pages. wiki NAME prints one.",
        });
        return hits.Count > 0 ? Ok : Found;
    }

    static int ListBarks(Game game, Settings settings, List<string> words, bool player)
    {
        if (player)
        {
            var own = Audio.BarkCatalogue.Player(game).Where(b => words.All(word => b.Kind.Contains(word, StringComparison.OrdinalIgnoreCase))).ToList();
            foreach (var bark in own)
                Console.WriteLine($"{bark.Kind}\t{bark.Event}");
            Console.WriteLine($"{own.Count} player barks, each in all twelve of the creator's voices.");
            return own.Count > 0 ? Ok : Found;
        }
        var barks = Audio.BarkCatalogue.Build(game, settings)
            .Where(b => words.All(word => new[] { b.Voice, b.Speaker, b.Mood, b.Key, b.Text }.Any(f => f.Contains(word, StringComparison.OrdinalIgnoreCase))))
            .ToList();
        foreach (var bark in barks)
            Console.WriteLine($"{bark.Voice}\t{bark.Speaker}\t{bark.Mood}\t{bark.Key}\t{bark.Text}");
        Console.WriteLine($"{barks.Count} barks.");
        return barks.Count > 0 ? Ok : Found;
    }

    static int GetVoice(Game game, Settings settings, string key, string folder)
    {
        Directory.CreateDirectory(folder);
        var lines = new List<string>();
        foreach (var recording in new Audio.VoiceLines(game, settings).Recordings(key))
        {
            var language = recording.Language switch { "English(US)" => "en", "Japanese(JP)" => "ja", var other => other };
            var wav = Path.Combine(folder, $"{key}_{language}.wav");
            Audio.VoiceLines.Decode(recording, wav);
            lines.Add($"{recording.Language}\t{recording.MediaId?.ToString() ?? "-"}\t{wav}");
        }
        return Lines(lines);
    }

    static int SpliceVoice(Game game, Settings settings, string output, IReadOnlyList<string> specs)
    {
        var voices = new Audio.VoiceLines(game, settings);
        var clips = new Dictionary<string, Audio.Clip>();
        var parts = new List<Audio.SplicePart>();
        var invariant = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var spec in specs)
        {
            var fields = spec.Split(':');
            if (fields is ["pause", var ms] && double.TryParse(ms, invariant, out var pause))
            {
                parts.Add(new Audio.SplicePause(pause / 1000));
                continue;
            }
            var range = fields.Length == 3 ? fields[2].Split('-') : [];
            if (range.Length != 2 || !double.TryParse(range[0], invariant, out var start) || !double.TryParse(range[1], invariant, out var end) || end <= start)
                throw new ArgumentException($"{spec} isn't a part. Write KEY:LANGUAGE:START-END in seconds, such as Main_gev_07_01_02_00805:en:0.00-1.20, or pause:MS.");
            var id = $"{fields[0]}:{fields[1]}";
            if (!clips.TryGetValue(id, out var clip))
            {
                var language = fields[1].ToLowerInvariant() switch { "en" => "English(US)", "ja" => "Japanese(JP)", var other => other };
                var recording = voices.Recordings(fields[0]).FirstOrDefault(r => r.Language.Equals(language, StringComparison.OrdinalIgnoreCase))
                                ?? throw new ArgumentException($"{fields[0]} has no {fields[1]} recording.");
                var wav = Path.Combine(Path.GetTempPath(), $"cardinal-{Guid.NewGuid():N}.wav");
                Audio.VoiceLines.Decode(recording, wav);
                clips[id] = clip = Audio.Clip.Read(wav);
                File.Delete(wav);
            }
            parts.Add(new Audio.SplicePiece(clip, id, start, end));
        }
        var line = Audio.Splice.Join(parts);
        line.Write(output);
        return Print($"Wrote {line.Seconds:0.00} s to {output}");
    }

    static int FindUses(Game game, string? table, string what)
    {
        var sources = TableCatalog.Discover(game);
        var index = UsedBy.Build(game, sources, Script.List(game));
        IReadOnlyList<Use> uses;
        if (table is null)
            uses = index.Value(what);
        else
        {
            var source = sources.FirstOrDefault(s => s.Id.Equals(table, StringComparison.OrdinalIgnoreCase))
                         ?? throw new ArgumentException($"No table named {table}. Run Cardinal list tables.");
            var row = source.Load(game).Rows.FirstOrDefault(r => r.Key == what)
                      ?? throw new ArgumentException($"{source.Id} has no row {what}.");
            uses = index.Row(game, source, row);
        }
        return uses.Count == 0
            ? Print("Nothing in the game's tables or scripts refers to it.")
            : Lines(uses.Select(u => $"{u.Place}\t{u.Row}\t{u.Field}\t{u.Note}"));
    }

    static int TakeSnapshot(Game game, Settings settings, string path, bool withMods)
    {
        var snapshot = Snapshot.Take(game, settings, withMods);
        snapshot.Save(path);
        return Print($"Saved {snapshot.Tables.Count} tables and {snapshot.Text.Count} languages from {snapshot.Version} to {path}");
    }

    static int ListChanges(Snapshot old, Snapshot now)
    {
        var changes = old.Compare(now);
        static string Show(string? value) => value?.Replace("\r\n", "\\n").Replace("\n", "\\n") ?? "";
        Lines(changes.Select(c => $"{c.In}\t{c.Place}\t{c.Row}\t{c.Field}\t" + (c.Old is null ? "added" : c.New is null ? "removed" : $"{Show(c.Old)}\t{Show(c.New)}")));
        Console.Error.WriteLine($"{changes.Count} changes from {old.Version} ({old.Taken:yyyy-MM-dd}) to {now.Version} ({now.Taken:yyyy-MM-dd}).");
        return changes.Count > 0 ? Found : Ok;
    }

    static string Culture(Game game, string culture) =>
        GameText.Find(game, culture) ?? throw new ArgumentException($"The game has no text in {culture}. Run Cardinal list cultures.");

    static ModProject OpenOrNew(string path) =>
        File.Exists(path) ? ModProject.Load(path) : new ModProject { Name = Path.GetFileNameWithoutExtension(path) };

    static int GetText(Game game, string culture, string key)
    {
        var lines = GameText.Load(game, Culture(game, culture)).Lines.Where(l => l.Key == key).ToList();
        if (lines.Count == 0 && game.SourceText(key) is { } english)
            return Print($"{Game.TextNamespace}\t{key}\t{english}\t(the string table's English: {culture} has no line of its own, so it shows this)");
        if (lines.Count == 0)
            throw new EditException($"{culture} has no line with the key {key}.");
        return Lines(lines.Select(l => $"{l.Namespace}\t{l.Key}\t{l.Text}"));
    }

    static int SetText(Game game, string projectPath, string culture, string ns, string key, string text)
    {
        culture = Culture(game, culture);
        var project = OpenOrNew(projectPath);
        if (TextEditing.SetAdded(project, culture, ns, key, text))
        {
            project.Save(projectPath);
            Console.WriteLine($"{culture} / {ns} / {key}: set for the text this project adds.");
            return Ok;
        }
        var original = TextEditing.Set(project, GameText.Load(game, culture), culture, ns, key, text);
        project.Save(projectPath);
        Console.WriteLine(text == original
            ? $"{culture} / {ns} / {key} is back to the game's own text; change removed."
            : $"{culture} / {ns} / {key}: {original} -> {text}. {project.Changes} changes in {projectPath}");
        return Ok;
    }

    static int ExportText(Game game, string culture, Options options)
    {
        culture = Culture(game, culture);
        var project = options.Value("project") is { } path ? LoadProject(path) : new ModProject();
        var output = options.Required("out");
        TextEditing.ExportCsv(project, GameText.Load(game, GameText.English), GameText.Load(game, culture), culture, output);
        Console.WriteLine($"Saved {culture} next to its English to {output}");
        return Ok;
    }

    static int ImportText(Game game, string culture, string csvPath, string projectPath)
    {
        culture = Culture(game, culture);
        if (!File.Exists(csvPath))
            throw new ArgumentException($"No file at {csvPath}.");
        var project = OpenOrNew(projectPath);
        var result = TextEditing.ImportCsv(project, GameText.Load(game, GameText.English), GameText.Load(game, culture), culture, csvPath);
        project.Save(projectPath);
        foreach (var line in result.Missing)
            Console.WriteLine($"not in the game  {line}");
        foreach (var line in result.EnglishChanged)
            Console.WriteLine($"English changed  {line}");
        Console.WriteLine($"Imported {result.Changed} changed lines into {projectPath} ({result.Unchanged} already matched). " +
                          $"Not in the game: {result.Missing.Count}. English changed since the export: {result.EnglishChanged.Count}.");
        return result.Missing.Count + result.EnglishChanged.Count == 0 ? Ok : Found;
    }

    static int ImportTable(Game game, Settings settings, string tableId, string csvPath, string projectPath)
    {
        var source = TableCatalog.Discover(game).FirstOrDefault(s => s.Id.Equals(tableId, StringComparison.OrdinalIgnoreCase))
                     ?? throw new ArgumentException($"No table named {tableId}. Run Cardinal list tables.");
        if (!File.Exists(csvPath))
            throw new ArgumentException($"No file at {csvPath}.");
        var project = OpenOrNew(projectPath);
        var result = TableEditing.ImportCsv(game, settings, project, source, csvPath);
        project.Save(projectPath);
        foreach (var missing in result.Missing)
            Console.WriteLine($"not in the game  {missing}");
        foreach (var problem in result.Problems)
            Console.WriteLine($"can't be set     {problem}");
        Console.WriteLine($"Imported {result.Changed} changed values into {projectPath}. " +
                          $"Not in the game: {result.Missing.Count}. Can't be set: {result.Problems.Count}.");
        return result.Missing.Count + result.Problems.Count == 0 ? Ok : Found;
    }

    static int ImportMod(Settings settings, string folder, string projectPath, string? snapshot)
    {
        if (!Directory.Exists(folder))
            throw new ArgumentException($"No folder at {folder}.");
        if (!Game.Containers(folder).Any())
            throw new ArgumentException($"{folder} has no .pak or .utoc files.");
        if (File.Exists(projectPath))
            throw new ArgumentException($"{projectPath} already exists. Import into a new project, then merge it with others.");
        var madeFor = snapshot switch
        {
            null => null,
            _ when File.Exists(snapshot) => Snapshot.Load(snapshot),
            _ when File.Exists(Snapshot.PathFor(snapshot)) => Snapshot.Load(Snapshot.PathFor(snapshot)),
            _ => throw new ArgumentException($"No snapshot at {snapshot}, and none saved for a version of that name."),
        };
        var result = ModImport.Import(settings, folder, Path.GetFileNameWithoutExtension(projectPath), madeFor);
        result.Project.Save(projectPath);
        if (result.ComparedWith is { } version)
            Console.WriteLine($"Compared with {version}, the version it was made for.");
        foreach (var skipped in result.Skipped)
            Console.WriteLine($"can't import  {skipped}");
        foreach (var file in result.Replaced)
            Console.WriteLine($"replaces      {file}");
        foreach (var group in result.Added.GroupBy(f => Path.GetDirectoryName(f)!.Replace('\\', '/')))
            Console.WriteLine($"its own       {group.Key}/ ({group.Count()} files)");
        Console.WriteLine($"Imported {result.Project.Changes} changes into {projectPath}, at priority {result.Project.Priority} so they outrank the mod's own tables. " +
                          $"Can't import: {result.Skipped.Count}. Game files it replaces whole: {result.Replaced.Count}. Files of its own: {result.Added.Count}.");
        if (result.Replaced.Count + result.Added.Count == 0)
            Console.WriteLine("Everything in it became a change, so remove the mod once the project is installed.");
        return result.Skipped.Count == 0 ? Ok : Found;
    }

    static int SetRule(Game game, Settings settings, string projectPath, string tableId, string field, string change, string? where)
    {
        var sources = TableCatalog.Discover(game).ToDictionary(s => s.Id, StringComparer.OrdinalIgnoreCase);
        var source = sources.GetValueOrDefault(tableId) ?? throw new ArgumentException($"No table named {tableId}. Run Cardinal list tables.");
        var rows = where is null ? null : Pairs(where, "--where");
        var project = OpenOrNew(projectPath);
        if (change.Equals("off", StringComparison.OrdinalIgnoreCase))
        {
            var label = new ValueRule(source.Id, field, rows, null, null, null).Label;
            if (!project.RemoveValueRule(label))
                throw new EditException($"The project has no rule for {label}.");
            project.Save(projectPath);
            return Print($"Removed the rule for {label}. {project.Changes} changes in {projectPath}");
        }
        var rule = ValueRules.Parse(source.Id, field, rows, change);
        var count = ValueRules.Check(game, settings, sources, project, rule);
        project.SetValueRule(rule);
        project.Save(projectPath);
        return Print($"{rule.Label}: {rule.Change}, which changes {count} values in the game as it is now. {project.Changes} changes in {projectPath}");
    }

    static Dictionary<string, string> Pairs(string text, string option) =>
        text.Split(',').Select(pair => pair.Split('=', 2)).ToDictionary(
            pair => pair[0].Trim(),
            pair => pair.Length == 2 ? pair[1].Trim() : throw new ArgumentException($"{option} takes FIELD=VALUE pairs, separated by commas."));

    static int AddEntry(Game game, Settings settings, string projectPath, string tableId, string row, string list, string? from, string? set)
    {
        var source = TableCatalog.Discover(game).FirstOrDefault(s => s.Id.Equals(tableId, StringComparison.OrdinalIgnoreCase))
                     ?? throw new ArgumentException($"No table named {tableId}. Run Cardinal list tables.");
        var target = source.Target ?? throw new EditException($"{source.Id} is read-only.");
        var table = source.Load(game);
        var index = table.Rows.ToList().FindIndex(r => r.Key == row);
        if (index < 0)
            throw new EditException($"{source.Id} has no row {row}. Entries go into rows the game has.");
        if (table.Field(index, list) is not Newtonsoft.Json.Linq.JArray entries)
            throw new EditException($"{list} isn't a list in {source.Id} / {row}.");
        var copied = from is null ? entries.Count - 1
            : int.TryParse(from, out var parsed) ? parsed : throw new ArgumentException("--from needs the number of the entry to copy, from 0.");
        var entry = new ListEntry(source.Id, row, list, copied, set is null ? [] : Pairs(set, "--set"));
        var project = OpenOrNew(projectPath);
        // A named item's {@number} only comes at Patch, so the check sees it numbered the way this game alone would.
        var probe = new ModProject { Name = project.Name, Hangers = [.. project.Hangers] };
        probe.SetListEntry(entry);
        if (EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), target.File).Check(target, Hangers.Provisional(game, probe).AddedListEntries[0]) is { } problem)
            throw new EditException(problem);

        project.SetListEntry(entry);
        project.Save(projectPath);
        return Print($"{entry.Label}. {project.Changes} changes in {projectPath}");
    }

    static int SetValue(Game game, Settings settings, string projectPath, string tableId, string row, string field, string value)
    {
        var source = TableCatalog.Discover(game).FirstOrDefault(s => s.Id.Equals(tableId, StringComparison.OrdinalIgnoreCase))
                     ?? throw new ArgumentException($"No table named {tableId}. Run Cardinal list tables.");
        var target = source.Target ?? throw new EditException($"{source.Id} is read-only.");
        var table = source.Load(game);
        var index = table.Rows.ToList().FindIndex(r => r.Key == row);
        if (index < 0)
            return SetAdded(settings, projectPath, source, target, row, field, value);

        var original = table.Field(index, field) is Newtonsoft.Json.Linq.JValue v ? Table.Cell(v) : null;
        var edit = new ModEdit(source.Id, row, field, value, original);
        var asset = EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), target.File);
        if (asset.Check(target, edit) is { } problem)
            throw new EditException(problem);

        var project = OpenOrNew(projectPath);
        var unchanged = ModEdit.Same(value, original);
        if (unchanged)
            project.Remove(source.Id, row, field);
        else
            project.Set(edit);
        project.Save(projectPath);
        Console.WriteLine(unchanged
            ? $"{source.Id} / {row} / {field} is back to its original value; change removed."
            : $"{source.Id} / {row} / {field}: {original} -> {value}. {project.Changes} changes in {projectPath}");
        return Ok;
    }

    // A value in a row the project adds lives in the addition itself, exactly like the window does it.
    static int SetAdded(Settings settings, string projectPath, TableSource source, EditTarget target, string row, string field, string value)
    {
        var project = OpenOrNew(projectPath);
        var added = project.FindRow(source.Id, row) ?? throw new EditException($"{source.Id} has no row {row}, and the project doesn't add one.");
        var changed = added with { Fields = new Dictionary<string, string>(added.Fields) { [field] = value } };
        if (EditableAsset.Load(settings, new Usmap(settings.MappingsFile!), target.File).Check(target, changed) is { } problem)
            throw new EditException(problem);
        project.SetRow(changed);
        project.Save(projectPath);
        return Print($"{source.Id} / {row} (new row) / {field}: {value}. {project.Changes} changes in {projectPath}");
    }

    static int NewItem(Game game, Settings settings, string projectPath, Options options)
    {
        var sources = TableCatalog.Discover(game);
        var from = options.Required("from");
        var kinds = ItemTemplate.Kinds(sources);
        TableSource kind;
        if (options.Value("category") is { } category)
            kind = kinds.FirstOrDefault(k => k.Id.Equals(category, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"{category} isn't an item kind. Item kinds: {string.Join(", ", kinds.Select(k => k.Id))}");
        else
        {
            var holding = kinds.Where(k => k.Load(game).Rows.Any(r => r.Key == from)).ToList();
            kind = holding.Count == 1
                ? holding[0]
                : throw new ArgumentException(holding.Count == 0
                    ? $"No item kind has an item {from}."
                    : $"Item {from} exists in {holding.Count} kinds, so say which with --category: {string.Join(", ", holding.Select(k => k.Id))}");
        }

        var project = OpenOrNew(projectPath);
        var named = options.Value("named");
        if (named is not null && options.Value("id") is not null)
            throw new ArgumentException("An item has a name (--named) or an ID (--id), not both.");
        var id = named is not null ? 0
            : options.Value("id") is { } text
                ? int.TryParse(text, out var parsed) ? parsed : throw new ArgumentException("--id needs a whole number.")
                : ItemTemplate.NextId(game, kind, project);
        var item = new NewItem(kind.Id, from, id, options.Required("name"), options.Required("description")) { OwnMesh = options.Has("own-mesh"), Hanger = named };
        var notes = ItemTemplate.Add(game, settings, project, sources, item);
        project.Save(projectPath);
        Console.WriteLine($"Added item {named ?? id.ToString()} to {kind.Id} in {projectPath}. Its text keys are in the project; set other languages with text set.");
        return Lines(notes);
    }

    static int Build(Game game, Settings settings, string projectPath, Options options)
    {
        var project = LoadProject(projectPath);
        var files = options.Has("install")
            ? ModBuilder.Install(game, settings, project, options.Has("force"))
            : ModBuilder.Build(game, settings, project, options.Required("out"));
        Console.WriteLine($"Built {project.Changes} changes into:");
        Lines(files);
        return options.Has("install") && project.NeedsPatch ? Patch(settings) : Ok;
    }

    static int NewTown(Game game, Settings settings, string projectPath, Options options)
    {
        var sources = TableCatalog.Discover(game);
        var project = OpenOrNew(projectPath);
        var id = options.Value("id") is { } text
            ? int.TryParse(text, out var parsed) ? parsed : throw new ArgumentException("--id needs a whole number.")
            : TownTemplate.NextId(sources.Single(s => s.Id == TownTemplate.Table).Load(game), project);
        var name = options.Required("name");
        var notes = TownTemplate.Add(game, settings, project, sources, new NewTown(options.Required("from"), id, name));
        project.Save(projectPath);
        Console.WriteLine($"Added the town {name} with ID {id:000} to {projectPath}.");
        return Lines(notes);
    }

    static int NewPart(Game game, Settings settings, string projectPath, Options options)
    {
        var sources = TableCatalog.Discover(game);
        var kind = PartTemplate.Kind(options.Required("kind"));
        var from = int.TryParse(options.Required("from"), out var start) ? start : throw new ArgumentException("--from needs a part ID.");
        var project = OpenOrNew(projectPath);
        var id = options.Value("id") is { } text
            ? int.TryParse(text, out var parsed) ? parsed : throw new ArgumentException("--id needs a whole number.")
            : PartTemplate.NextId(game, sources.Single(s => s.Id == kind.Parts).Load(game), project, kind, from);
        var notes = PartTemplate.Add(game, settings, project, sources, new NewPart(kind.Name, from, id, options.Has("own-mesh")));
        project.Save(projectPath);
        Console.WriteLine($"Added {kind.Name} {id} to {projectPath}.");
        return Lines(notes);
    }

    static int NewLine(Game game, string projectPath, Options options)
    {
        var project = OpenOrNew(projectPath);
        var (at, before) = (options.Value("after"), options.Value("before")) switch
        {
            ({ } after, null) => (after, false),
            (null, { } step) => (step, true),
            _ => throw new ArgumentException("new line needs one of --after STEP or --before STEP."),
        };
        var line = new NewLine(options.Required("script"), at, options.Required("text"), options.Value("voice"), before, options.Has("camera"), options.Has("silent"))
        {
            If = options.Value("if") is { } earlier
                ? earlier.Split('=') is [var name, var pick] && int.TryParse(pick, out var number) && number > 0
                    ? new Remembered(name.Trim(), number)
                    : throw new ArgumentException("--if takes NAME=PICK, as in helped=1: the name a choice remembered and the option, from 1.")
                : null,
            On = options.Value("on"),
        };
        var key = LineTemplate.Add(game, project, line);
        project.Save(projectPath);
        return Print($"Added line {key} to {projectPath}. It shows its English in every language until it gets its own.");
    }

    static int NewNpc(Game game, Settings settings, string projectPath, Options options)
    {
        var project = OpenOrNew(projectPath);
        var id = options.Value("id") is { } text
            ? int.TryParse(text, out var parsed) ? parsed : throw new ArgumentException("--id needs a whole number.")
            : NpcTemplate.NextId(game, project);
        double? turn = options.Value("turn") is { } degrees
            ? double.TryParse(degrees, NumberStyles.Float, CultureInfo.InvariantCulture, out var yaw) ? yaw : throw new ArgumentException("--turn needs a number of degrees.")
            : null;
        int? gives = options.Value("gives") is { } quest
            ? int.TryParse(quest, out var number) ? number : throw new ArgumentException("--gives needs a quest number, as in 20900.")
            : null;
        var at = options.Required("at");
        if (at == "here")
        {
            var spot = NpcTemplate.LastSpot(settings.PaksFolder)
                       ?? throw new ArgumentException("No spot saved yet. With Cardinal Mappings installed, stand where the NPC should and press Ctrl+F7 in game.");
            if (NpcTemplate.Fits(game, spot, options.Required("from")) is { } elsewhere)
                throw new ArgumentException(elsewhere);
            (at, turn) = (spot.At, turn ?? spot.Turn);
            Console.WriteLine($"Standing it where you stood at {spot.Saved:t}: {spot.At}, facing {spot.Turn}.");
        }
        var npc = new NewNpc(options.Required("from"), id, at, turn, options.Value("script"), gives, options.Value("name"));
        var notes = NpcTemplate.Add(game, settings, project, TableCatalog.Discover(game), npc);
        project.Save(projectPath);
        Console.WriteLine($"Added NPC {id} to {projectPath}.");
        return Lines(notes);
    }

    static int VrmInfo(string file)
    {
        var license = Seed.Vrm.License(file);
        var verdict = Seed.Vrm.Judge(license);
        var lines = new List<string>
        {
            $"{(license.Title.Length > 0 ? license.Title : Path.GetFileName(file))} by {(license.Authors.Count > 0 ? string.Join(", ", license.Authors) : "an unnamed author")} (VRM {license.Version})",
            verdict.Shareable ? "Sharing: allowed, as a mod others can download." : "Sharing: not allowed. A build for your own use only: " + string.Join(" ", verdict.Reasons),
        };
        lines.AddRange(verdict.Asks.Select(a => "Confirm first: " + a));
        lines.AddRange(verdict.Credits.Select(c => "Credit: " + c));
        lines.AddRange(license.Fields.Select(f => $"  {f.Key}\t{f.Value}"));
        lines.Add("Parts:");
        lines.AddRange(Seed.Vrm.Parts(file).Select(p => $"  {p.Kind}\t{p.Mesh}\t{p.Material}"));
        return Lines(lines);
    }

    static int ShowAsset(Game game, Settings settings, string package)
    {
        var asset = Asset(game, settings, package);
        return Lines(asset.Values().Select(v => $"{v.Path}\t{v.Value}").Concat(asset.Unset().Select(f => $"{f}\t(default)")));
    }

    static int SetField(Game game, Settings settings, string projectPath, string package, string field, string value)
    {
        var edit = new FieldEdit(package.Split('.')[0], field, value);
        if (Asset(game, settings, edit.Asset).Check(edit) is { } problem)
            throw new EditException(problem);
        var project = OpenOrNew(projectPath);
        project.SetFieldEdit(edit);
        project.Save(projectPath);
        return Print($"Set {field} in {edit.Asset} to {(value.Length > 0 ? value : "nothing")} in {projectPath}.");
    }

    static EditableAsset Asset(Game game, Settings settings, string package) =>
        package.StartsWith("/Game/") && game.Provider.Files.ContainsKey(AssetCopier.File(package.Split('.')[0]))
            ? EditableAsset.Load(settings, new UAssetAPI.Unversioned.Usmap(settings.MappingsFile!), game.Spelling(AssetCopier.File(package.Split('.')[0])))
            : throw new EditException($"The game has no asset {package}. Give its /Game path, as in /Game/ROD/Blueprints/GameplayEffect/Item/GE_Item_U_00001.");

    static int Look(Game game, Settings settings, string projectPath, string npc, List<string> changes)
    {
        var id = int.TryParse(npc, out var parsed) ? parsed : throw new ArgumentException("The NPC is its ID, a whole number like 90000.");
        var project = ModProject.Load(projectPath);
        if (changes.Count == 0)
            return Lines(NpcLook.Read(game, settings, project, id).Select(f => $"{f.Key}\t{f.Value}"));
        NpcLook.Set(game, settings, project, id, changes.ToDictionary(
            c => c.Contains('=') ? c[..c.IndexOf('=')] : throw new ArgumentException($"{c} needs to be FIELD=VALUE, as in Pupil=3."),
            c => c[(c.IndexOf('=') + 1)..]));
        project.Save(projectPath);
        return Print($"Changed {changes.Count} {(changes.Count == 1 ? "thing" : "things")} about NPC {id}'s look in {projectPath}.");
    }

    static int NewChoice(Game game, string projectPath, Options options)
    {
        static string[] Split(string text) => text.Split('|', StringSplitOptions.TrimEntries);
        var offered = Split(options.Required("options"));
        List<ChoiceResponse>? responses = null;
        if (options.Value("responses") is { } said)
        {
            var words = Split(said);
            var voices = options.Value("voices") is { } barks ? Split(barks)
                : throw new ArgumentException("Each response needs a bark from barks, or silent, in --voices, in the same order.");
            if (voices.Length != words.Length)
                throw new ArgumentException($"--voices needs one bark or silent for each of the {words.Length} responses.");
            responses = words.Zip(voices, (text, voice) => voice.Equals("silent", StringComparison.OrdinalIgnoreCase)
                ? new ChoiceResponse(text, Silent: true)
                : new ChoiceResponse(text, voice)).ToList();
        }
        List<string?>? spoken = null;
        if (options.Value("said") is { } kinds)
        {
            var player = Audio.BarkCatalogue.Player(game);
            spoken = Split(kinds).Select(kind => kind.Length == 0 ? null
                : (player.FirstOrDefault(b => b.Kind.Equals(kind, StringComparison.OrdinalIgnoreCase))
                   ?? throw new ArgumentException($"There's no player bark {kind}. barks --player lists them.")).Event).ToList();
        }
        var gestures = options.Value("gestures") is { } moves
            ? Split(moves).Select(move => move.Length == 0 ? Gesture.None
                : Enum.TryParse<Gesture>(move, true, out var gesture) ? gesture
                : throw new ArgumentException($"{move} isn't a gesture. Use nod, shake, or leave it empty.")).ToList()
            : null;
        var project = ModProject.Load(projectPath);
        var keys = LineTemplate.Add(game, project, new NewChoice(options.Required("script"), options.Required("after"), offered, responses, spoken, gestures) { Remember = options.Value("remember") });
        project.Save(projectPath);
        return Print($"Added {keys.Count} dialogue options ({string.Join(", ", keys)}) to {projectPath}. Translate them on the Text tab like any other line.");
    }

    static int NewQuest(Game game, Settings settings, string projectPath, Options options)
    {
        var project = OpenOrNew(projectPath);
        int Number(string text, string option) => int.TryParse(text, out var n) ? n : throw new ArgumentException($"--{option} needs a quest number, as in 20020.");
        var quest = new NewQuest(Number(options.Required("from"), "from"),
            options.Value("id") is { } id ? Number(id, "id") : QuestTemplate.NextId(game, project),
            options.Required("name"), options.Value("description") ?? "");
        var notes = QuestTemplate.Add(game, settings, project, quest);
        project.Save(projectPath);
        Console.WriteLine($"Added quest {quest.Id} to {projectPath}.");
        return Lines(notes);
    }

    static int NewAsset(Game game, Settings settings, string projectPath, string from, string package)
    {
        var project = OpenOrNew(projectPath);
        var copy = new AssetCopy(from, package);
        if (AssetCopier.Check(game, settings, AssetRegistry.Read(game.Provider.SaveAsset(AssetRegistry.File)), copy) is { } problem)
            throw new EditException($"{package}: {problem}");
        project.SetAsset(copy);
        project.Save(projectPath);
        return Print($"Added {package} as a copy of {from}. {project.Changes} changes in {projectPath}");
    }

    // Prints what Patch did: mod items first, since their patch brings assets the registry has to list, then the
    // registry. Problems exit with Found, because the assets they name will be no-shows in game.
    static int Patch(Settings settings)
    {
        var items = HangerPatch.Build(settings);
        foreach (var (name, number) in items.Numbers.OrderBy(n => n.Key, StringComparer.Ordinal))
            Console.WriteLine($"numbered {name} as {number}");
        if (items.NoErrand)
            Console.WriteLine("problem  Some installed mods sell goods only on some days, which needs Cardinal's Errand in ue4ss\\Mods. It isn't installed, so those goods won't show.");
        var result = RegistryPatch.Build(settings);
        foreach (var copy in result.Added)
            Console.WriteLine($"listed {copy.Package} (copy of {copy.From})");
        foreach (var problem in result.Problems)
            Console.WriteLine($"problem  {problem}");
        Console.WriteLine(result.Pak is null
            ? "No installed mod adds assets, so no registry patch is needed. Any old one was removed."
            : $"Registry patch with {result.Added.Count} new assets: {result.Pak}");
        var clashes = ModConflicts.Scan(settings).Clashes();
        foreach (var (mods, files) in clashes)
            Console.WriteLine($"clash    {mods} replace the same {files} game {(files == 1 ? "file" : "files")}, so only one copy shows in game. Merge them to keep both.");
        return result.Problems.Count == 0 && clashes.Count == 0 && !items.NoErrand ? Ok : Found;
    }

    static ModProject LoadProject(string path) =>
        File.Exists(path) ? ModProject.Load(path) : throw new ArgumentException($"No mod project at {path}.");

    static int Clean(Game game, string projectPath)
    {
        var project = LoadProject(projectPath);
        var (edits, text) = ModClean.Redundant(game, project);
        foreach (var edit in edits)
            Console.WriteLine($"same as the game  {edit.Label}  {edit.Value}");
        foreach (var edit in text)
            Console.WriteLine($"same as the game  {edit.Label}");
        ModClean.Clean(game, project);
        project.Save(projectPath);
        return Print($"Removed {edits.Count + text.Count} changes that matched the game. {project.Changes} changes left in {projectPath}");
    }

    static int NewSeed(string folder)
    {
        SeedProject.Create(folder);
        return Print($"Made a Seed project in {folder}. Put your images in its {SeedProject.TexturesFolder} folder and meshes in its {SeedProject.MeshesFolder} folder; its Read me.txt explains where.");
    }

    static int BuildSeed(Game game, Settings settings, string folder, Options options)
    {
        var build = options.Has("install")
            ? SeedProject.Install(game, settings, folder, options.Has("force"))
            : SeedProject.Build(game, settings, folder, options.Required("out"));
        foreach (var note in build.Notes)
            Console.WriteLine(note);
        return Print($"Built {string.Join(", ", build.Files.Select(Path.GetFileName))}" + (options.Has("install") ? " into Paks\\~mods." : "."));
    }

    static int Check(Game game, Settings settings, string projectPath)
    {
        var project = LoadProject(projectPath);
        var problems = ModBuilder.Check(game, settings, project);
        foreach (var problem in problems)
            Console.WriteLine($"{(problem.Blocks ? "can't build" : "changed   ")}  {problem}");
        Console.WriteLine(problems.Count == 0
            ? $"All {project.Changes} changes still fit the game."
            : $"Of {project.Changes} changes, can't be made any more: {problems.Count(p => p.Blocks)}. Original value changed: {problems.Count(p => !p.Blocks)}.");
        return problems.Count == 0 ? Ok : Found;
    }

    static int Merge(Game game, Settings settings, IReadOnlyList<string> projectPaths, Options options)
    {
        var projects = projectPaths.Select(LoadProject).ToList();
        var (merged, clashes) = ModMerge.Merge(projects);
        foreach (var clash in clashes)
            Console.WriteLine(clash);
        var files = options.Has("install")
            ? ModBuilder.Install(game, settings, merged, options.Has("force"))
            : ModBuilder.Build(game, settings, merged, options.Required("out"));
        Console.WriteLine($"Merged {projects.Count} projects, {merged.Changes} changes, {clashes.Count} decided by order, into:");
        Lines(files);
        if (options.Has("install") && options.Has("remove-single-builds"))
            foreach (var file in projects.SelectMany(p => ModBuilder.Installed(settings, p)))
            {
                File.Delete(file);
                Console.WriteLine($"Removed {file}");
            }
        return options.Has("install") && merged.AddedAssets.Count > 0 ? Patch(settings) : Ok;
    }

    static int ListConflicts(Options options) => Guarded(() =>
    {
        var conflicts = ModConflicts.Scan(options.Apply(Settings.Load()));
        foreach (var mod in conflicts.Mods)
            Console.WriteLine($"mod\t{mod.Name}\t{mod.Assets.Count} {(mod.Assets.Count == 1 ? "file" : "files")}" +
                (mod.Stamp is null ? "" : $"\tbuilt for {mod.Stamp.Game}{(conflicts.Stale(mod) ? ", rebuild it" : "")}"));
        foreach (var conflict in conflicts.Conflicts)
            Console.WriteLine($"conflict\t{conflict.Asset}\t{conflict.Outcome()}");
        Console.WriteLine($"{conflicts.Mods.Count} mods installed, {conflicts.Conflicts.Count} files with a conflict.");
        return conflicts.Conflicts.Count == 0 ? Ok : Found;
    });

    static int Lines(IEnumerable<string> lines)
    {
        foreach (var line in lines)
            Console.WriteLine(line);
        return Ok;
    }

    static int Print(string text)
    {
        Console.WriteLine(text);
        return Ok;
    }

    static int Fail(int code, string message)
    {
        Console.Error.WriteLine(message);
        return code;
    }

    sealed class Options
    {
        static readonly HashSet<string> Flags = ["download-oodle", "with-mods", "install", "force", "remove-single-builds", "real-names", "own-mesh", "silent", "camera", "player", "personal", "spoilers"];
        static readonly HashSet<string> Valued = ["paks", "key", "usmap", "oodle", "unreal", "blender", "like", "as", "out", "only", "project", "from", "id", "name", "description", "category", "kind", "where", "set", "headers", "script", "after", "before", "text", "at", "turn", "voice", "base", "gives", "options", "responses", "voices", "said", "gestures", "named", "remember", "if", "on"];

        // Kept exactly as typed: row keys, values and paths care about case. Command words don't, so shout them if you like.
        public List<string> Words { get; } = [];
        readonly Dictionary<string, string?> values = [];

        public static Options Parse(string[] args)
        {
            var options = new Options();
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] is "--help" or "-h" or "/?")
                    options.Words.Add("help");
                else if (!args[i].StartsWith("--"))
                    options.Words.Add(args[i]);
                else if (Flags.Contains(args[i][2..]))
                    options.values[args[i][2..]] = null;
                else if (Valued.Contains(args[i][2..]) && i + 1 < args.Length)
                    options.values[args[i][2..]] = args[++i];
                else
                    throw new ArgumentException($"Unknown option or missing value: {args[i]}");
            }
            return options;
        }

        public bool Has(string name) => values.ContainsKey(name);

        public string? Value(string name) => values.GetValueOrDefault(name);

        string? Full(string name) => Value(name) is { } path ? Path.GetFullPath(path) : null;

        public string Required(string name) =>
            Value(name) ?? throw new ArgumentException($"--{name} is required for this command.");

        public Settings Apply(Settings settings)
        {
            // Full paths, since retoc and repak run from Cardinal's own folder and would get lost otherwise.
            settings.PaksFolder = Full("paks") ?? settings.PaksFolder;
            settings.AesKey = Value("key") ?? settings.AesKey;
            settings.MappingsFile = Full("usmap") ?? settings.MappingsFile;
            settings.OodleFile = Full("oodle") ?? settings.OodleFile;
            settings.UnrealFolder = Full("unreal") ?? settings.UnrealFolder;
            settings.BlenderFile = Full("blender") ?? settings.BlenderFile;
            return settings;
        }
    }
}
