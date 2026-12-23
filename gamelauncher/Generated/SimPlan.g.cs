// Generated from sheets/sim_players.json (with missions, zones, doors, block_doors, exits, shops, shop_items, class_picks) by tools/gen.py. Do not edit.
namespace GameLauncher.Generated
{
    public sealed class SimMission { public string Id, Title; public int Counter; public uint Quest; public int[] Door; public int[][] Blocks; public uint EndQuest; public int[] End; }
    public sealed class SimBuy { public int Shop; public int[] Index, Price; public uint[] Code; public string[] Name; }
    public static class SimPlan
    {
        public const int StartDelaySeconds = 180, MostPlayers = 1000, BetweenMs = 500, LingerLo = 40, LingerHi = 100;
        public static readonly float[] WalkArea = { 0.0f, 0.0f, -325.0f, 60.0f }; public const float WalkSpeed = 45.0f;
        public const string Template = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAF/AAAAAAYAAAAGAAEABgACAAAAAwEBAAQAKAAFAAAAAAAAAAAAAAAA/38AADy2AgD/fwAA/38AAAAAAADvjQAA//8CAHnUAACaPwEA2h0BAP//AAD//wAADwcAABNqAAABAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABAAAAAQAAAAEAAAABAAAAAQAAAAEAAAABAAAAAQAAAAEAAAABAAAAAQAAAAEAAAABAAAAAQAAAAEAAAABAAAA", XuidPrefix = "51a0b07000000";
        public static readonly string[] Names = { "Aria", "Bastian", "Ciel", "Dorin", "Elsa", "Faro", "Gale", "Hana", "Ivo", "Juno", "Kaito" };
        public static readonly int[] Jobs = { 0, 1, 2 };
        public static readonly string[] JobNames = { "Hunter", "Ranger", "Force" };
        public static readonly SimMission[] Missions =
        {
            new SimMission { Id = "unsafe-passage", Title = "Unsafe Passage", Counter = 0, Quest = 1000000u, Door = new[] { 9, 9001, 1 }, Blocks = new[] { new[] { 0, 1200 }, new[] { 1, 1201 }, new[] { 2, 1131 } }, EndQuest = 1100000u, End = new[] { 9, 9001, 0 } },
            new SimMission { Id = "mad-creatures", Title = "Mad Creatures", Counter = 2, Quest = 1010000u, Door = new[] { 9, 9001, 1 }, Blocks = new[] { new[] { 0, 110 }, new[] { 1, 120 }, new[] { 2, 130 } }, EndQuest = 1100000u, End = new[] { 8, 9000, 0 } },
            new SimMission { Id = "de-ragan", Title = "Plains Overlord", Counter = 30, Quest = 1020000u, Door = new[] { 8, 9000, 1 }, Blocks = new[] { new[] { 0, 101 }, new[] { 1, 102 }, new[] { 2, 103 }, new[] { 3, 100 } }, EndQuest = 1100000u, End = new[] { 8, 9000, 0 } },
        };
        public static readonly float[][] ToShops = { new[] { 192.0f, 34.7f, -520.0f }, new[] { 4.4f, 116.9f, -891.5f }, new[] { -2.8f, 226.4f, -1289.9f }, new[] { -482.0f, 280.0f, -1052.0f }, new[] { -487.0f, 5.5f, 2.0f }, new[] { -572.0f, 0.0f, -245.0f } };
        public static readonly float[][] ToGrinder = { new[] { 192.0f, 34.7f, -520.0f }, new[] { 225.0f, 80.0f, -1511.0f } };
        public static readonly SimBuy BuyWeapon = new SimBuy { Shop = 0, Index = new[] { 0, 35, 17, 9, 32, 15, 22 }, Code = new[] { 0x01010000u, 0x01140000u, 0x01090000u, 0x01060000u, 0x01130000u, 0x01070000u, 0x010A0000u }, Price = new[] { 250, 180, 220, 300, 290, 280, 200 }, Name = new[] { "Sword", "Handgun", "Saber", "Twin Saber", "Twin Handgun", "Twin Dagger", "Dagger" } };
        public static readonly SimBuy BuyGrinder = new SimBuy { Shop = 3, Index = new[] { 12 }, Code = new[] { 0x0F010000u }, Price = new[] { 300 }, Name = new[] { "Fruit Juice" } };
        public const int GrindShop = 93; public const uint GrinderCode = 0x0F010000u;
    }
}
