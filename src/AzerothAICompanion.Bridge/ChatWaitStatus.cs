namespace AzerothAICompanion.Bridge;

internal sealed class ChatWaitStatus
{
    private readonly string[] activities =
    [
        "Taking a sip of my brew",
        "Tinkering with a gizmo",
        "Strolling through the library",
        "Letting the whelp out",
        "Looking for that quest",
        "Looking out over Gnomeregan",
        "Telling a tall tavern tale",
        "Burning through a raid",
        "Pickpocketing a priest",
        "Asking a guard for directions",
        "Untangling my fishing line",
        "Polishing my hearthstone",
        "Counting my last three copper",
        "Chasing a runaway sheep",
        "Teaching a murloc Common",
        "Learning to speak Murloc",
        "Feeding the gryphons",
        "Rolling greed on a spoon",
        "Waiting for the zeppelin",
        "Missing the boat again",
        "Checking the other bank",
        "Making room for one more bag",
        "Looking for a bigger bag",
        "Haggling with a goblin",
        "Reading the goblin fine print",
        "Dusting off my spellbook",
        "Conjuring a little snack",
        "Asking a mage for a portal",
        "Stepping out in Darnassus",
        "Taking the Deeprun Tram",
        "Racing a rat in the tram",
        "Browsing the auction house",
        "Bidding on my own boots",
        "Dancing on a mailbox",
        "Fishing in the fountain",
        "Sharing a pint with a dwarf",
        "Braiding a dwarf's beard",
        "Sharpening a very dull axe",
        "Picking peacebloom",
        "Sniffing out a copper vein",
        "Smelting my spare change",
        "Stitching up a torn tabard",
        "Dyeing my robes purple",
        "Trying on a pair of pauldrons",
        "Squeezing through a doorway",
        "Checking my durability",
        "Dodging the repair bill",
        "Finding the dungeon entrance",
        "Taking a shortcut through lava",
        "Backing away from the eggs",
        "Counting whelps",
        "Running back from the graveyard",
        "Blaming the lag",
        "Marking the skull",
        "Waiting for the ready check",
        "Reminding the tank to breathe",
        "Giving the healer a mana break",
        "Asking who pulled",
        "Sneaking past a sleeping dragon",
        "Tiptoeing around a devilsaur",
        "Scratching a kodo behind the ears",
        "Brushing my nightsaber",
        "Saddling a very small pony",
        "Watering a druid",
        "Looking for a rogue",
        "Looking for that rogue again",
        "Debating a talking sword",
        "Consulting the innkeeper",
        "Unrolling a dusty map",
        "Turning the map right side up",
        "Following the yellow exclamation mark",
        "Looking under the quest log",
        "Checking behind the waterfall",
        "Climbing the wrong mountain",
        "Taking the scenic flight",
        "Watching the sun set in Mulgore",
        "Skimming stones in Loch Modan",
        "Avoiding the lifts in Undercity",
        "Getting lost in Ironforge",
        "Waving at the Stormwind guards",
        "Roasting boar ribs",
        "Seasoning the mystery stew",
        "Baking another mana biscuit",
        "Negotiating with a chicken",
        "Counting the legs on a spider",
        "Hunting for the fourth hoof",
        "Rolling for the last slice",
        "Checking my lucky rabbit's foot",
        "Asking the spirits for a hint",
        "Putting the world map away",
    ];

    private int next;
    private long startedAt;
    private long seconds;
    private long typingStartedAt;
    internal bool IsTyping { get; private set; }
    private long lastRotation;

    internal void Start(long nowMilliseconds)
    {
        startedAt = nowMilliseconds / 1000;
        lastRotation = -1;
    }

    internal string Text(long nowMilliseconds)
    {
        seconds = Math.Max(0, nowMilliseconds / 1000 - startedAt);
        if (seconds / 6 != lastRotation)
        {
            if (next == activities.Length) next = 0;
            if (next == 0) Random.Shared.Shuffle(activities);
            next++;
            lastRotation = seconds / 6;
            typingStartedAt = nowMilliseconds;
        }
        return Frame(nowMilliseconds);
    }

    internal string Frame(long nowMilliseconds)
    {
        var activity = activities[next - 1];
        var elapsed = Math.Max(0, nowMilliseconds - typingStartedAt);
        var count = (int)Math.Min(activity.Length, 1 + elapsed / 30);
        IsTyping = count < activity.Length;
        var suffix = IsTyping
            ? (elapsed / 200 % 2 == 0 ? "_" : "")
            : new string('.', 1 + (int)(seconds % 3));
        return $"{seconds / 60}:{seconds % 60:00}  ·  {activity[..count]}{suffix}";
    }
}
