using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace HopelessEncounters.Bridge
{
    // ==================================================================
    //  Manual - the mod explained IN THE GAME, to somebody who will never
    //  open a text file.
    //
    //  PURE. The words and the structure; GameBridge opens the screen.
    //
    //  WHY THIS EXISTS WHEN THERE IS ALREADY A 120KB MANUAL.TXT.
    //
    //  Because almost nobody reads it, and that is not a criticism of
    //  anybody. A player who has just subscribed is IN a world, in a suit,
    //  and the manual is a file in a mod folder they would have to alt-tab,
    //  navigate to and scroll. The number of people who will do that is
    //  small, and the number who will do it BEFORE they are already
    //  confused is smaller still.
    //
    //  So this is the same knowledge, cut for a different reader:
    //
    //    MANUAL.txt  is for somebody who wants to know how it WORKS.
    //                It explains mechanisms, and it is where the reasoning
    //                lives. It stays exactly as it is.
    //
    //    this file   is for somebody who wants to know what to DO. Topics
    //                are jobs a player wants done, in the order they will
    //                want them, in the words they would use.
    //
    //  ORGANISED BY TASK, NOT BY FEATURE. "Making money" rather than
    //  "the economy subsystem". A player does not know they want the
    //  economy subsystem; they know they are broke.
    //
    //  SHORT PAGES. A wall of text inside a scroll box fails the same way
    //  the text file does. Every topic here is meant to be read standing
    //  up, in one screen, and to end by naming the ONE command that starts
    //  the thing it just described.
    //
    //  DECLARED COMMANDS. Each topic lists the commands it covers, and
    //  DocCheck asserts that every command open to players appears in at
    //  least one topic. That is what stops this rotting: add a command and
    //  the build fails until somebody has told a player what it is for.
    //
    //  THE COMMANDS ARE SPLIT BY WHO MAY TYPE THEM, and that split is
    //  checked too. The first draft of this file listed nine ADMIN
    //  commands - traffic, ships, flags, factions, stores, reach, mods,
    //  status, selftest - as though an ordinary player could type them.
    //  On a dedicated server they could not, and the manual would have
    //  been lying to them on its own front page. That is the exact failure
    //  that got an earlier version of this mod unlisted, so it is now a
    //  build error: Commands may contain nothing that is admin-gated, and
    //  Admin may contain nothing that is not.
    //
    //  NO COLUMNS, AND THAT IS NOT A STYLE CHOICE. The screen this is
    //  drawn on is MyGuiScreenText, whose description box is set to the
    //  game's "White" font - checked in Keen's own IL, not assumed. That
    //  font is PROPORTIONAL, so a block laid out as
    //
    //      /hope market          what is for sale near you
    //      /hope buy <item> <n>  buy
    //
    //  does not line up: the second column starts wherever the first
    //  happened to end. The first draft of this file was full of them.
    //  Everything is "label - description" on one line now, and ManualTest
    //  fails on any interior run of two spaces so it cannot creep back.
    //
    //  Leading indentation is fine - equal numbers of spaces are equal
    //  widths. It is only alignment ACROSS unequal prefixes that breaks.
    //
    //  In singleplayer you are the admin, so the admin pages are not dead
    //  weight there - which is why they are shown, and labelled, rather
    //  than hidden.
    // ==================================================================

    /// <summary>One page of the in-game manual.</summary>
    public class ManualTopic
    {
        /// <summary>What the player types: /hope manual money</summary>
        public string Key = "";

        /// <summary>Heading on the page and in the contents.</summary>
        public string Title = "";

        /// <summary>One line in the contents. Says what the page is FOR.</summary>
        public string Summary = "";

        /// <summary>The page. Written in the second person, in plain words.</summary>
        public string Body = "";

        /// <summary>Commands this page explains that ANY player may type.
        /// DocCheck uses the union of these to prove nothing open to players
        /// is undocumented, and that nothing admin-gated is listed here.</summary>
        public string[] Commands = new string[0];

        /// <summary>
        /// This page's body is built when it is opened, not stored here.
        ///
        /// A flag rather than a name check, so the exemption it buys - from
        /// the harness rule that every page must have a real body - is
        /// visible on the page that claims it, and so the harness can prove
        /// only one page claims it.
        /// </summary>
        public bool Generated;

        /// <summary>Commands this page explains that only an admin may type.
        /// Listed separately and labelled on the page, because telling a
        /// player to type something the server will refuse is worse than
        /// not mentioning it.</summary>
        public string[] Admin = new string[0];

        public ManualTopic(string key, string title, string summary, string[] commands,
                           string body)
            : this(key, title, summary, commands, new string[0], body)
        {
        }

        public ManualTopic(string key, string title, string summary, string[] commands,
                           string[] admin, string body)
        {
            Key = key; Title = title; Summary = summary;
            Commands = commands ?? new string[0];
            Admin = admin ?? new string[0];
            Body = body ?? "";
        }
    }

    public static class Manual
    {
        /// <summary>The command that opens it. One, short, and mentioned
        /// anywhere a player might be stuck.</summary>
        public const string OpenCommand = "/hope manual";

        public static List<ManualTopic> Topics()
        {
            var t = new List<ManualTopic>();

            t.Add(new ManualTopic("start", "Start here",
                "What this mod is, and the first ten minutes",
                new[] { "manual", "guide", "help", "howto", "start", "hopecoin", "version",
                        "diag", "find", "quiet" },
                new[] { "traffic" },
@"This mod fills the space around you with people who have their own
business. Convoys carry cargo somewhere. Stations buy and sell at prices
that came from the game's own recipes. Patrols answer to somebody. Rob
any of them and the people who own them will come and find you.

None of it needs another mod, and none of it needs you to do anything
special to start.

THE FIRST TEN MINUTES

  1. Fly somewhere and look up. Traffic passes overhead on real
     courses, at real altitudes. It is going somewhere.

  2. Find a station and get inside its range. /hope market shows you
     what it buys, what it sells and for how much.

  3. Sell something. /hope sell Iron 1000.

That is the whole loop. Everything else in here is a way of making that
loop pay better, or a way of getting into trouble doing it.

If you would rather be walked through earning your first money step by
step, type /hope hopecoin. /hope howto and /hope start do the same
thing. It is a guided tour, not a wall of text.

/hope help lists every command you personally may type.
/hope manual brings this back, and /hope guide is the same command for
anybody who guesses that word first.
/hope version says which build you are on, which is the first line of
any bug report.

THREE COMMANDS WORTH KNOWING FIRST

/hope diag - when nothing seems to be happening. It says how many
encounters the mod tried to place, how many it placed, and the reason it
gave up on the rest. A quiet world and a broken mod look identical from
in here; this is what tells them apart. It is also the best thing to
paste into a bug report.

/hope quiet - stops the mod sending you notifications. Everything keeps
working, it just stops talking. Asking twice does not undo it; only
/hope quiet off brings them back. Remembered per person, so you are
not silencing anybody else, and it survives a restart.

  /hope quiet <subject> silences ONE thing instead of all of them:
  welcome, fleet, contracts, reputation, law, factions. Add off to
  bring that one back. /hope quiet status says what you are hearing
  and what it last said to you. Name an LCD [hope log] and none of it
  is lost however much you switch off.

/hope find <word> - searches every command by name and description.
/hope find sell, /hope find bounty."));

            t.Add(new ManualTopic("money", "Making money",
                "Mining, hauling, contracts, and a currency you can mine",
                new[] { "balance", "rig", "unrig", "rigs", "supply", "ledger", "send", "audit" },
@"Four ways, roughly in order of how quickly they pay.

SELL WHAT YOU DIG. The plainest one. Every price comes from what the ore
actually refines into, so refining before you sell is worth doing rather
than a rounding error. /hope market shows what a station pays.

TAKE CONTRACTS. /hope jobs lists honest work - usually hauling something
somewhere. /hope take <number> claims one. They pay coin AND standing,
which matters more than it sounds; see the Standing page.

RUN A SHOP. Turn your own grid into a trading post and let other people
buy from you. See the Your own shop page.

MINE HOPECOIN. The mod has its own currency. Register a grid as a mining
rig with /hope rig and its REAL power draw earns you a share of every
issuance - so a bigger, better powered rig earns more, and an unpowered
one earns nothing. /hope rigs shows yours and /hope unrig takes one off
the books when you want the grid back. /hope supply shows how much
is left; the reward halves on a schedule, so early rigs earn more than
late ones.

Every transaction lands in a hash-chained ledger. /hope ledger reads it,
/hope audit prints the fingerprint. That is there so nobody - including
the server owner - can quietly rewrite what you earned.

/hope balance is what you have. /hope send <player> <amount> pays
somebody."));

            t.Add(new ManualTopic("trade", "Buying and selling",
                "Stations, prices, and why they vary",
                new[] { "market", "buy", "sell", "shelf", "keep", "keeping", "restock" },
                new[] { "stores", "economy", "stock", "reach" },
@"Get within range of a station and trade with it.

  /hope market - what is for sale near you, with prices
  /hope buy <item> <n> - buy
  /hope sell <item> <n> - sell
  /hope shelf - one station's whole board

STANDING ORDERS. Say once how much of something you want to keep on
hand, and stop doing the arithmetic at every counter.

  /hope keep <item> <n> - keep n of it; 0 stops keeping it
  /hope keeping - what you keep, what you hold, what you are short of
  /hope restock - buy every shortfall this station can fill

Nothing is ever bought without you asking. /hope restock is the only
thing that spends, it only spends at the station you are stood at, and
it buys the shortfall and no more.

PRICES ARE NOT RANDOM. Each one is worked out from the refinery yields
and assembler recipes the game itself ships. Ore is worth less than the
ingots it makes, which are worth less than the components. That means
processing is genuinely profitable rather than decorative.

Prices also move with the world. A war on a faction's supply line shows
up in what its stations charge, and your own standing moves the number
you personally are quoted - see the Standing page.

STATIONS RUN OUT. What a station has is real stock that depletes as
people buy it and comes back as it restocks. If it will not sell you
something, it has not got it.

DISTANCE. /hope market shows how far away each station is. If nothing
is listed you have not found one yet - keep flying, and look for
outposts rather than asteroids."));

            t.Add(new ManualTopic("hauling", "Hauling for profit",
                "Where the same goods are worth more, and how to find out",
                new[] { "deals" },
@"Every market prices the same goods differently, so the same crate of
iron is worth more at one counter than another. That gap is the whole
trade.

  /hope deals - the best runs from every market you can see

It reads every station and every open player shop at once, pairs the
cheapest place to buy each thing against the dearest place to sell it,
and sorts by margin. It never pairs a place with itself, and it skips
anywhere that has none of the item in stock.

ONE RUN PER GOOD. The second-best pair for the same item is the same
trip with a worse number on it, so it is left off to make room for
something else to carry.

WHAT MOVES THE NUMBERS. Prices carry a regional offset - a fixed,
world-seeded lean that makes one part of space cheap for a good and
another part dear for the same one. It does not drift, so a run you
find today is still there tomorrow, and a route learned is worth
knowing.

ON A SCREEN. Put [hope deals] in an LCD's custom data and the board
updates itself. A station screen showing live margins is how somebody
who has never typed a command finds out there is money in flying."));

            t.Add(new ManualTopic("shop", "Your own shop",
                "Sell to other players from your own grid",
                new[] { "shop", "closeshop", "list", "unlist", "want", "shops",
                        "shopbuy", "shopsell" },
@"One command turns the grid you are standing on into a trading post.

  /hope shop - open this grid as a shop
  /hope list <item> <price> - offer something at your price
  /hope want <item> <price> - offer to BUY something at your price
  /hope unlist <item> - stop trading it
  /hope closeshop - shut it

Your stock is REAL. It comes out of the containers on the grid, and what
somebody buys leaves them. You cannot sell what you have not got, and
you do not need to tell the mod what you have - it looks.

Other players find you with /hope shops, buy with /hope shopbuy, and
sell into your want list with /hope shopsell.

There is a terminal counter too: open a store block on a shop grid and
the mod adds a panel with the stock, a quantity and Buy and Sell buttons,
so a customer never has to type anything.

A SHOPFRONT. Put [hope sign] in an LCD's name and it becomes a sign:
the shop's name, what it deals in, the prices, and whether each one is
cheap or dear for this part of space. It reads as a stranger would see
it, so it works on somebody else's screen as well as your own.

YOUR OWN LINE ON IT. Put a line of your own words in the block's custom
data and it goes on the sign, under the name. One line, forty
characters, printable text only - long enough for a boast and not long
enough for a conversation.

AND A PICTURE. The sign puts the icon of whatever you are selling
behind the text, so it reads from across a hangar. Nothing is
downloaded for this - it is the game's own item icon, the same one in
your inventory - so it is right in every language and for every item any
mod adds. A shop that has sold out of something advertises the next
thing instead."));

            t.Add(new ManualTopic("crime", "Getting into trouble",
                "What counts as a crime, and what comes after you",
                new[] { "record", "fine", "bribe", "licence", "license" },
@"Attacking a ship is one thing. What you do next is several more.

Grinding a hull, emptying a hold, carrying the goods while they are
still hot, and selling them on are FOUR SEPARATE OFFENCES and they
stack. A tidy pirate who takes the cargo and leaves is in less trouble
than one who strips the wreck.

NOBODY SHOOTS YOU FOR NOTHING. At zero standing or better you are not
a target - only pirates, who are hostile to everyone, and a warrant.

Cross the threshold and Warden ships are sent after you specifically.
Dying does not clear it. /hope record is your rap sheet: what you did,
how hot you are, and who is currently looking for you.

WAYS OUT

  /hope fine - pay it off
  /hope bribe - pay somebody to look away
  /hope licence - buy the right to carry what you are carrying
  /hope license - the same command, spelt the other way
  /hope jobs - work it off honestly, and contracts return standing

The syndicate will buy anything and asks nothing, at a price that
reflects the lack of questions. They are the last door open once the
lawful factions have closed theirs, and they are at war with all three,
so using them costs you standing everywhere else."));

            t.Add(new ManualTopic("standing", "Standing and factions",
                "Why some stations serve you and some do not",
                new[] { "record", "join", "franchise", "whois" },
                new[] { "factions" },
@"There are four factions and they each keep score of you separately.

  HTCU - Consolidated Haulage. Runs the convoys and the outposts.
  HMGD - Deeprock Mining Guild. Digs, refines, sells.
  HWDN - Warden Contracts. Enforcement, paid by people who own things.
  HSYN - Frontier Syndicate. Buys anything, asks nothing, pays less.

/hope record shows where you stand with each of them, alongside
anything they hold against you.

STANDING IS NOT COSMETIC. It moves the price you are personally quoted,
whether a station will trade with you at all, whether you can charter
their ships, and eventually whether they invite you to join.

It goes down when you rob them or their friends, and up when you take
their contracts. Getting back in favour is deliberately slower than
falling out of it.

/hope join takes an invitation once you have earned one.
/hope franchise buys a standing arrangement with one of them.
/hope whois tells you who owns the thing you are looking at, which is
worth checking before you shoot it."));

            t.Add(new ManualTopic("jobs", "Contracts",
                "Honest work, and what it pays",
                new[] { "jobs", "take" },
@"/hope jobs lists what is on offer near you. /hope take <number> claims
one.

Most are hauling: pick something up, put it somewhere else, get paid.
They are worth taking even when the money is unremarkable, because they
pay STANDING with the faction that posted them - and standing is what
decides your prices, your access, and whether anybody will work for you
later.

Jobs expire. If you claim one and wander off, it goes back on the
board."));

            t.Add(new ManualTopic("encounters", "What is out there",
                "Reading the traffic, and what it is doing",
                new[] { "word", "whois" },
                new[] { "traffic", "ships", "flags", "planets" },
@"Everything this mod spawns is doing something specific, and you can
usually tell what by watching it.

CONVOYS are going somewhere, loaded, and they belong to somebody.
PATROLS answer to a faction and will come and look at you.
DERELICTS are already dead and worth stripping - though see the Getting
into trouble page about what stripping things costs you.
WARDENS turn up because somebody called them, and the somebody is
usually you.

/hope whois names the owner of whatever you are pointed at. Use it
before you open fire, not after.

/hope word is what the crews on stations are saying. It is the cheapest
way to find out what has been happening near you.

STORY FLAGS. Thirty-six of the encounter rules are linked: clear a
pirate relay and the reprisal arrives later, on its own schedule,
because of what you did. You are not told when a flag is set. You find
out when the consequence turns up.

ONE THING WORTH KNOWING: airborne encounters are held up by the mod
re-applying their velocity. If the mod is removed or switched off,
anything it was flying comes down. While it flies a warship, that ship's
own AI Flight block is switched off so the two do not fight: it holds its
altitude and fights with its turrets."));

            t.Add(new ManualTopic("fleet", "Ships that take your orders",
                "Charter, command or rent a ship, and tell it where to go",
                new[] { "fleet", "command", "hire", "order", "stance", "release",
                        "recall", "offer", "unoffer", "squad", "disband" },
@"Three ways to get a ship that answers to you.

CHARTER - /hope hire <id> <minutes>
  Rent an encounter from the faction that owns it. They have to think
  well enough of you to take the job, and the better they like you the
  cheaper it is.

COMMAND - /hope command
  Stand on a grid you built and take command of it. No fee, no time
  limit. Nobody can be sitting in it - a commanded ship is flown by the
  mod, not by a pilot.

RENT - /hope offer <rate>
  Lists YOUR ship for other players, and /hope hire takes somebody
  else's. The fee goes to its owner. /hope unoffer takes it off the
  market again, and if you /hope recall one you have hired out, the
  unused minutes are refunded exactly.

GIVING ORDERS

  /hope order <id> hold - stop where you are
  /hope order <id> move <place> - go there and stop
  /hope order <id> escort - follow me
  /hope order <id> patrol <place> - circle that spot
  /hope stance <id> defensive | aggressive | holdfire

WHAT A STANCE DOES TO THE GUNS

  defensive - weapons on, shoots back, never starts anything with a
  neutral. The default.
  aggressive - weapons on, engages enemies and neutrals alike.
  holdfire - weapons switched OFF, not just told to stop. A turret
  with its flags cleared still fires at a missile.

  The reply says how many weapons it reached, and it is re-applied
  about once a minute so a turret built later comes into line.
SPEED. A commanded ship flies at what YOUR WORLD allows, read from
the world itself - so a speed mod is matched with nothing to set up.
Fleet/CruiseSpeed overrides it, never above the world's own cap.

  If another mod drives your weapons this mod leaves them alone and
  says so. See Settings.
  /hope release <id> - give it back

The place for a move or a patrol is a name off YOUR OWN GPS LIST.

SQUADRONS. /hope squad alpha 100 200 300 groups ships; after that
'alpha' works anywhere an id does. /hope disband alpha undoes it.

/hope fleet shows everything you command and everything for hire.

THIS IS NEW AND IT IS NOT PROVEN. Fleet command shipped without a long
play session behind it. If it misbehaves, a server owner can switch it
off with Fleet/Enabled in the config and nothing else in the mod is
affected. Please report what it did."));

            t.Add(new ManualTopic("bridge", "The command ship",
                "How far your orders reach, and the console that sends them",
                new[] { "bridge" },
@"Orders have a range, and the range is a block you built.

ON FOOT - 500m from you, with nothing built at all. Enough to order a
ship you are standing next to.

FLAGSHIP - the broadcast radius of the best working RADIO antenna on the
grid carrying your fleet console. Build a bigger antenna, reach further,
up to a ceiling of 50.0km.

LASER - unlimited, to ONE ship, while a laser antenna aboard stays
connected.

WHAT YOU ACTUALLY HAVE TO BUILD

  A text panel named [fleet] - that one block makes the grid your
  flagship. You must OWN the panel; ownership of the hull is not
  what is checked.

  A radio antenna, on that same grid, that is built, powered, working
  AND set to broadcast. An antenna switched to receive-only is not
  relaying anybody's orders and gives you no reach at all. This is the
  most common reason a finished flagship does nothing.

  A laser antenna, if you want the third tier. It has to read Connected,
  and it has to be AIMED: the ship it commands is whichever grid sits
  within 500 m of the point the laser is pointed at. Aim it at empty
  space and the tier does nothing.

If you own several consoles, the one with the best antenna is your
flagship. Nothing to register.

Out of reach does not cancel an order - a ship told to hold a position
keeps holding it. It just will not take a NEW one, and it says which of
the three reasons applied.

THE CONSOLE. Rename any text panel to include [fleet] and it becomes a
fleet console: the screen lists what you command and what it is doing,
and the block's own terminal carries the orders as BUTTONS. Pick a ship,
pick a waypoint, press Move. Nothing to type.

THE PLOT. Rename a panel to include [tactical] and it draws a plan view
of your fleet - contacts at their real bearings, lines to where they are
going, and rings for your command range. Ships you can see but cannot
reach are drawn hollow.

/hope bridge puts you in a detached camera above your flagship.
/hope bridge off puts you back."));

            t.Add(new ManualTopic("staff", "The people",
                "Who is on a station, and what they are doing",
                new[] { "staff", "word" },
@"Stations and larger ships are crewed, and the crew are not scenery.

Each one has a job and works through it: a storekeeper minds a counter
and restocks it, a medic does rounds and treats people, a miner works a
face and hauls what they cut. They walk between tasks, and /hope staff
tells you what each of them is on.

A site hires a replacement when somebody is gone, and until 2026-09-23
it could not tell its own staff from a player, so it hired one every
half a minute and worlds filled up with engineers. Surplus crew are now
cleared away as each site is serviced, and hiring has a limit.

They remember what they have just done, which is what makes it a shift
rather than one job on repeat. Before 2026-09-13 nothing recorded a
finished task, so a keeper at an empty counter cashed up forever and a
miner never cut ore. They can also be hurt now - their health was a
number that never moved, so a medic could never find anybody to treat.

THEY DO THE IMPORTANT JOB, NOT THE NEAR ONE. Each person weighs up what
is worth doing against how long it takes, and until 2026-09-16 the
arithmetic had those the wrong way round: a job three times as important
lost to one a third as important if the important one meant a walk. So a
keeper stood at an empty counter counting the till while the shelves
stayed bare, which read as laziness and was actually a divided fraction.
Now importance decides, and the length of the job only breaks a tie
between two that matter about equally.

You will see this. Crews walk further and look busier, and a station
whose shelves you have emptied puts somebody on restocking rather than
on whatever was closest.

Nineteen custom animation clips ship with the mod so a person looks like
they are doing the job they were given - a counter worked, a rifle at low
ready, a drill in an ore face. In every build before 2026-09-07 none of
them played: the files were missing four of the six tags the game's model
loader reads, so it rejected all nineteen and everyone stood in the
default pose. The files were rewritten and the clips are in. See STAFF
ANIMATIONS in MANUAL.txt for what was wrong and how to check it yourself.

/hope staff lists who is aboard the things you have found.
/hope word is what they are saying about recent events.

They notice you. An armed stranger changes what the unarmed ones plan to
do. And if your standing with their faction is bad enough, a dockhand
may stop what he is doing, tell you exactly what he thinks of you, and
go back inside without you.

Killing the storekeeper closes the counter until somebody replaces
them, which is the clearest example of the rule: these people have
mechanical consequences, not just labels."));

            t.Add(new ManualTopic("panels", "Screens you build",
                "Put any readout on an LCD by renaming the block",
                new[] { "hud", "manual" },
@"Name a text panel after a command and it shows that command.

    [hope market] - prices near you
    [hope record] - your rap sheet, on a wall
    [hope rigs] - what your mining rigs are earning
    [hope balance] - what you are holding
    [hope shops] - other players' shops
    [hope deals] - where the same goods are worth more
    [hope fleet] - what you command

Anything else in the name is ignored, so 'Bridge LCD 3 [hope market]'
works. The panel reads as WHOEVER OWNS THE BLOCK, so it shows your
balance on your base and nothing useful on somebody else's.

Panels only READ. A name asking for something that spends, spawns or
changes anything is refused, and the panel says so and lists what it
would accept instead. That is deliberate: a command on a five second
timer with nobody watching is a machine for repeating a mistake.

THREE PANELS HAVE BUTTONS, because reading is not enough for them:

  [jobs] - the contract board. Lists the work on offer, and its
  terminal carries that list with a Take button. The contract goes to
  whoever PRESSES it, not to whoever owns the board.

  [rig] - the mining panel. Power, share and earnings for the grid it
  is on, with a button to register or unregister that grid, so you
  never type /hope rig while standing on it.

  [hope settings] - the settings panel. Shows what the world is set to
  right now, and its terminal carries a button for each thing worth
  changing: pause and resume armed spawns, the three difficulties, the
  notice levels, a Silence button for each subject the mod talks about,
  and the diagnosis. You never have to type a command to run this mod.

  The buttons only appear on a panel named for them, so naming one LCD
  is what puts them there and no other screen in your base changes.
  Each button sends the command it is labelled with, as YOU, so an
  admin-only switch stays admin-only when it is a button.

[hope log] - THE RECORD SCREEN, and the answer if this mod talks too
much. It shows everything the mod has said to the block's owner,
newest first, with the subject beside each line - and it records them
WHETHER OR NOT THEY WERE SHOWN. So you can silence the mod completely
and lose nothing: it is all on the screen when you want it, marked
(silenced) so you can tell which you never saw. Do not build the
screen and there is no screen. It has no buttons; it only reads.

OTHER SCREENS

  A store block on a shop grid gains a trading counter in its terminal.
  A panel named [fleet] is a fleet console and [tactical] is a plan
  view - see The command ship.

  /hope manual is this, on a full screen.

  RICH HUD MASTER, if you have it, gets the same readouts as terminal
  pages. /hope hud opens it. It is not required, and now that panels
  exist nothing is lost without it.

A server owner can turn all of this off with Panels/Enabled."));

            t.Add(new ManualTopic("settings", "Settings",
                "What a server owner can change, and the switches that matter",
                new string[0],
                new[] { "config", "reload", "prefabs", "groups", "spawn", "clear",
                        "kill", "tick", "setflag", "clearflag", "mes" },
@"Everything is in HopelessEncounters.xml in the world's storage folder.
Every rule, prefab, price, altitude, faction and cooldown is editable,
and old configs are migrated forward on load with a note saying what
changed and why. /hope config says where the file is.

TURNING PARTS OF IT OFF

Every subsystem switches off on its own, and none of them takes the
others down with it. Set these in HopelessEncounters.xml.

EconomyEnabled false - no currency, prices, station stock or trading.
AirborneTraffic false - nothing flies overhead any more.
Enabled false under Crime - no theft consequences, no wanted level, no
hunters.
HostilesEnabled false - armed spawns stop while trade and traffic carry
on. /hope pause does the same thing without editing anything.
BehaviourEnabled false - ships stop steering and simply drift.
NpcCombatEnabled false - crew stop shooting.
PersonnelWalk false - staff stand at their posts instead of walking.
Enabled false under Fleet - no chartering, orders or squadrons.
Enabled false under Panels - LCD readouts stop.
WeaponControl - who drives your turrets. auto stands aside when a
weapon framework such as WeaponCore is installed and is the default.
never leaves every weapon exactly as the game shipped it. always
drives them anyway, which is yours to choose and not advised
alongside a framework.
Notices off - the mod stops putting anything on your screen. A single
player can use /hope quiet instead, which is remembered per person.

THE SWITCHES WORTH KNOWING

  Enabled - the master switch for the whole mod
  Fleet/Enabled - fleet command, the consoles and the plots
  Panels/Enabled - the [hope ...] block readouts and their buttons
  Mes/ImportWhen - whether pack content is imported when MES is
  installed. WhenMesAbsent by default, so nothing spawns twice
  Crime/Enabled - the crime and reputation loop
  NpcCombatEnabled - whether NPCs shoot back
  PersonnelPlanning - whether crew plan their own work
  PersonnelSendOff - whether unwelcome visitors get told so
  MaxActiveEncounters - how much traffic the world holds at once

Turning any of them off is a supported thing to do, not a workaround.
If a feature is misbehaving, switching it off should leave the rest of
the mod working normally - and if it does not, that is a bug worth
reporting.

The commands below are admin-only because they change the world rather
than describe it. In singleplayer you are the admin, so they are all
available to you there."));

            t.Add(new ManualTopic("trouble", "Something is wrong",
                "How to find out what, and how to report it usefully",
                new[] { "version" },
                new[] { "selftest", "status", "mods" },
@"FIRST: /hope version. It says what build you are on and what is
switched on in this world. Every bug report should start with it.

THEN, IF YOU CAN: /hope selftest.

On every world load the mod probes every single game API it uses and
logs the result. If something is broken, that probe names it - which is
the difference between 'the mod does not work' and a fix. The command
that re-runs it is admin-only, so on a server you may need to ask
whoever runs it; in singleplayer you are the admin and can just type it.

Either way the result is already in the log as a line reading
SelfTest: <n>/<n> passed. Paste that into any bug report. It is the
single most useful thing you can send.

IF A FEATURE MISBEHAVES, switch that feature off in the config rather
than removing the mod - see the Settings page. Fleet/Enabled is the one
to reach for if anything about commanding ships goes wrong.

WHAT IS KNOWN TO BE UNPROVEN. This is a public beta. Fleet command and
the command ship have had no long play session. The crime loop and NPC
gunfire have had far more automated testing than human testing. None of
that is hidden from you because you are the person who will find out
first.

REPORTING. Discord. The workshop comments are closed:

    https://discord.gg/e6dnBMQmpR

Bring /hope selftest, what you were doing, what you expected, and what
the log said. If another mod might be involved, say which ones are
loaded - the log names them. This mod is published in this state so
that it can be told what is wrong with it."));

            // THE REFERENCE PAGE, AND IT IS DELIBERATELY EMPTY HERE.
            //
            // Its body is built from the live command registry when it is
            // opened - see Manual.CommandPageKey - so it cannot drift out of
            // step with the software the way a typed list would.
            //
            // Its Commands array is empty ON PURPOSE. DocCheck proves every
            // player command is explained on some page by taking the union
            // of those arrays; a page that named all seventy-eight would
            // satisfy that rule for everything and quietly retire it. This
            // page is a reference, not an explanation, and the explanations
            // still have to exist.
            t.Add(new ManualTopic(CommandPageKey, "Every command",
                "The full list, generated from what this build actually registers",
                new string[0],
@"Generated when you open it.") { Generated = true });

            return t;
        }

        /// <summary>Find a topic by key, loosely - somebody typing 'fleets'
        /// or 'FLEET' means the fleet page.</summary>
        public static ManualTopic Find(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            var all = Topics();

            for (int i = 0; i < all.Count; i++)
                if (string.Equals(all[i].Key, key, StringComparison.OrdinalIgnoreCase))
                    return all[i];

            for (int i = 0; i < all.Count; i++)
                if (all[i].Key.StartsWith(key, StringComparison.OrdinalIgnoreCase) ||
                    key.StartsWith(all[i].Key, StringComparison.OrdinalIgnoreCase))
                    return all[i];

            // Then by what the page is about, so 'reputation' finds standing.
            for (int i = 0; i < all.Count; i++)
                if (all[i].Title.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    all[i].Summary.IndexOf(key, StringComparison.OrdinalIgnoreCase) >= 0)
                    return all[i];

            return null;
        }

        /// <summary>
        /// Somebody typed a command name instead of a topic. Point them at
        /// the page that explains it, because "no such topic" when you have
        /// typed a real command is a stupid answer.
        /// </summary>
        public static ManualTopic ForCommand(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            string want = command.TrimStart('/');
            if (want.StartsWith("hope ", StringComparison.OrdinalIgnoreCase))
                want = want.Substring(5);
            want = want.Trim();
            if (want.Length == 0) return null;

            var all = Topics();
            for (int i = 0; i < all.Count; i++)
            {
                for (int c = 0; c < all[i].Commands.Length; c++)
                    if (string.Equals(all[i].Commands[c], want, StringComparison.OrdinalIgnoreCase))
                        return all[i];
                for (int c = 0; c < all[i].Admin.Length; c++)
                    if (string.Equals(all[i].Admin[c], want, StringComparison.OrdinalIgnoreCase))
                        return all[i];
            }
            return null;
        }

        /// <summary>The contents page.</summary>
        public static string Contents()
        {
            var sb = new StringBuilder();
            sb.Append(
@"Everything below is a page. Open one with:

    /hope manual <name>

You can also type a command's name instead of a page name and it will
open whichever page explains that command.

");
            var all = Topics();
            for (int i = 0; i < all.Count; i++)
            {
                var t = all[i];
                sb.Append(t.Key).Append(" - ").Append(t.Title).Append('\n');
                sb.Append("     ").Append(t.Summary).Append('\n').Append('\n');
            }

            sb.Append(
@"Short version, if you are reading none of this: fly somewhere, find a
station, and type /hope market. Then sell it something.");
            return sb.ToString();
        }

        /// <summary>The page itself, with the commands it covers listed at
        /// the end so somebody can act without scrolling back up.</summary>
        public static string Page(ManualTopic topic)
        {
            if (topic == null) return "";
            var sb = new StringBuilder();
            sb.Append(topic.Body.TrimEnd());

            if (topic.Commands.Length > 0)
            {
                sb.Append("\n\n");
                sb.Append("COMMANDS ON THIS PAGE\n");
                for (int i = 0; i < topic.Commands.Length; i++)
                    sb.Append("    /hope ").Append(topic.Commands[i]).Append('\n');
            }

            if (topic.Admin.Length > 0)
            {
                sb.Append("\n");
                sb.Append("ADMIN ONLY - these are refused unless you are an admin.\n");
                sb.Append("In singleplayer that is you.\n");
                for (int i = 0; i < topic.Admin.Length; i++)
                    sb.Append("    /hope ").Append(topic.Admin[i]).Append('\n');
            }

            sb.Append("\n").Append("/hope manual - the list of pages.");
            return sb.ToString();
        }

        /// <summary>What is printed to chat when somebody asks for a page
        /// that is not there. Names the nearest thing rather than just
        /// saying no.</summary>
        public static string NotFound(string asked)
        {
            var sb = new StringBuilder();
            sb.Append("No manual page called '").Append(asked == null ? "" : asked)
              .Append("'. Pages: ");
            var all = Topics();
            for (int i = 0; i < all.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(all[i].Key);
            }
            return sb.ToString();
        }

        /// <summary>What the OK button says on the contents page, where
        /// there is nowhere further back to go. Small thing; it is the only
        /// control on the screen and "OK" tells nobody anything.</summary>
        public static string CloseCaption { get { return "Back to it"; } }

        /// <summary>
        /// What the OK button says on a page you arrived at FROM the
        /// contents. The screen has exactly one button, so this is the back
        /// button - and it has to say where it goes, because a reader four
        /// pages deep who presses something labelled "Close" and lands in
        /// the world has been thrown out rather than navigated.
        /// </summary>
        public static string BackCaption { get { return "Contents"; } }

        /// <summary>
        /// The key of the generated page: every command, with what it does,
        /// built from the live registry at the moment it is opened.
        ///
        /// It is a page rather than a topic body because a LIST OF COMMANDS
        /// TYPED INTO A MANUAL IS A LIST THAT GOES STALE. The other fourteen
        /// pages explain things and mention the handful of commands that do
        /// them; this one is a reference, and a reference that disagrees
        /// with the software is worse than no reference.
        /// </summary>
        public const string CommandPageKey = "commands";

        /// <summary>Title bar of the screen.</summary>
        public static string ScreenTitle { get { return "HOPELESS ENCOUNTERS"; } }

        /// <summary>Every non-admin command the manual claims to explain.
        /// DocCheck compares this against what is actually registered.</summary>
        public static List<string> DocumentedCommands()
        {
            var found = new List<string>();
            var all = Topics();
            for (int i = 0; i < all.Count; i++)
                for (int c = 0; c < all[i].Commands.Length; c++)
                    if (!found.Contains(all[i].Commands[c])) found.Add(all[i].Commands[c]);
            return found;
        }

        /// <summary>Every admin command the manual claims to explain.</summary>
        public static List<string> DocumentedAdminCommands()
        {
            var found = new List<string>();
            var all = Topics();
            for (int i = 0; i < all.Count; i++)
                for (int c = 0; c < all[i].Admin.Length; c++)
                    if (!found.Contains(all[i].Admin[c])) found.Add(all[i].Admin[c]);
            return found;
        }
    }
}
