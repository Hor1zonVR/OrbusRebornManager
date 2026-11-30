using OrbusRebornManager;
using System;
using System.Collections.Generic;
var bow = new ServerItemEntry(619, "Ancient Bow", "bw_t_01.png",
    "Test bow", "rare", "classweapon", "weapon", "archer", 30, "");
var dye = new ServerItemEntry(1337, "Red Dye", "test.png",
    "Dye description", "common", "item", "none", "", 1, "");
var mageArmor = new ServerItemEntry(6, "Mages Shirt", "chest.png", "",
    "uncommon", "equipment", "chest", "runemage", 10, "");
if (bow.Category != "Bows" || dye.Category != "Dyes" || mageArmor.Category != "Armour")
    throw new Exception("Catalogue item classification failed.");
var items = new Dictionary<int,ServerItemEntry> { [619]=bow };
var slot = OrbusInventorySlot.Parse(199,
    "619@1@{\"itemLevel\":30,\"armor\":40,\"maxDurability\":120,\"durability\":88,\"affixes\":[\"plusdotdmg\"]}",
    items);
if (!slot.TryGetDurability(out var current, out var maxDurability) ||
    current != 88 || maxDurability != 120)
    throw new Exception("Saved durability bar values were not decoded.");
if (slot.Slot != 199 || slot.ItemId != 619 || slot.Name != "Ancient Bow" ||
    !slot.ItemStats.Contains("itemLevel: 30") ||
    !slot.ItemStats.Contains("maxDurability: 120") ||
    !slot.ItemStats.Contains("durability: 88") ||
    !slot.ItemStats.Contains("plusdotdmg"))
    throw new Exception("Saved item instance stats or durability were not decoded.");
var empty = OrbusInventorySlot.Parse(0, "0", items);
if (empty.ItemId != 0 || empty.ItemStats != "Empty")
    throw new Exception("Empty slot decoder failed.");
var plain = OrbusInventorySlot.Parse(1, "619@1", items);
if (!plain.ItemStats.Contains("No rolled item stats"))
    throw new Exception("Plain grant cannot fabricate equipment modifiers.");
// Real Player.inventory uses @ at the top level. Nested contained-items can
// legitimately embed percent-delimited strings and must not be split apart.
var nestedSlot = OrbusInventorySlot.Parse(45,
    """1564@1@{"containedItems":["1508%1%{}"]}""", items);
if (nestedSlot.ItemId != 1564 || !nestedSlot.Metadata.Contains("1508%1%{}"))
    throw new Exception("Nested inventory percent encoding was incorrectly split.");
var malformed = OrbusInventorySlot.Parse(225,
    """768%1%{"itemLevel":30,"itemPlusLevel":0,"rarity":"uncommon","affixes":[]}""", items);
if (!malformed.ParseWarning.Contains("malformed"))
    throw new Exception("Malformed experimental top-level percent encoding was not flagged.");
Console.WriteLine("PASS: category filters and safe inventory instance stats.");

var fields = new Dictionary<string,string>
{
    ["skill_level"] = "{\"archer\":2,\"bard\":1,\"runemage\":30,\"orbhealer\":1,\"swordboard\":1}",
    ["skill_xp"] = "{\"archer\":3037,\"bard\":0,\"runemage\":42300,\"orbhealer\":0,\"swordboard\":0}"
};
var classes = ServerClassProgress.Read(fields);
if (classes.Count != 5 || classes[0].DisplayName != "Runemage" || classes[0].Level != 30 ||
    !classes.Any(x => x.DisplayName == "Archer" && x.Level == 2 && x.RecordedXp == 3037) ||
    !classes.Any(x => x.DisplayName == "Musketeer") ||
    !classes.Any(x => x.DisplayName == "Warrior"))
    throw new Exception("Saved per-class level/XP fields were not decoded.");
Console.WriteLine("PASS: real per-class progression fields.");

string artRoot = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
    "OrbusItemArtTest-" + Guid.NewGuid().ToString("N"));
string originalArtRoot = LocalItemArtwork.DirectoryPath;
try
{
    string nested = System.IO.Path.Combine(artRoot, "Assets", "Sprite");
    System.IO.Directory.CreateDirectory(nested);
    string localIcon = System.IO.Path.Combine(nested, "BW_T_01.PNG");
    System.IO.File.WriteAllText(localIcon, "test"); // path-only match, not a real texture
    LocalItemArtwork.DirectoryPath = artRoot;
    LocalItemArtwork.RefreshIndex();
    if (LocalItemArtwork.IndexedFileCount != 1 ||
        !string.Equals(bow.IconPath, localIcon, StringComparison.OrdinalIgnoreCase) ||
        LocalItemArtwork.FindIcon("../BW_T_01.PNG") != null)
        throw new Exception("Recursive, case-insensitive asset icon lookup failed.");
    Console.WriteLine("PASS: local Sprite/Texture2D export folder indexing.");
}
finally
{
    LocalItemArtwork.DirectoryPath = originalArtRoot;
    LocalItemArtwork.RefreshIndex();
    if (System.IO.Directory.Exists(artRoot))
        System.IO.Directory.Delete(artRoot, true);
}

int[] nativeAttack = {275,303,334,367,405,446,491,541,596,656,723,796,877,966,1064,1172,1290,1421,1565,1724,1899,2092,2304,2537,2795,3078,3390,3734,4112,4529,4989,5494,6052,6665,7341,8085,8905,9808,10802,11897,13104,14432,15895,17507,19282,21237,23390,25761,28373,31250};
for (int level = 1; level <= nativeAttack.Length; level++)
    if (EquipmentStatScaling.Attack(level, 0) != nativeAttack[level - 1])
        throw new Exception("Native attack table mismatch at level " + level);
foreach (var sample in new[] { (5,1,425), (20,1,1809), (30,1,4753), (30,4,5494), (30,6,6052), (30,8,6665) })
    if (EquipmentStatScaling.Attack(sample.Item1, sample.Item2) != sample.Item3)
        throw new Exception("Native plus-rank scaling mismatch.");
if (EquipmentStatScaling.Durability(30,6) != 350 ||
    EquipmentStatScaling.Armour(30,6,"chest") != 420 ||
    EquipmentStatScaling.Armour(30,6,"head") != 340 ||
    EquipmentStatScaling.Armour(5,4,"chest") != 160)
    throw new Exception("Native armour/durability scaling mismatch.");
Console.WriteLine("PASS: native 1–50 attack table, half-level enhancement, armour and durability.");
