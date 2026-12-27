using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace LightInfo
{
    public class LightReading
    {
        public int Level;
        // Bright enough to keep monsters from spawning.
        public bool Safe;
    }

    // Where the HUD measures, and the light there as it matters to monsters.
    public class LightMeter
    {
        // Drifters, bowtorns and shivers spawn at a block light up to this (maxLightLevel in the entity
        // assets, 1.22.7), measured in the block their feet are in. A player's low temporal stability
        // and a temporal storm weaken the light (StabilityInfo).
        public const int MaxSpawnLight = 7;

        // Sunlight is a separate rule (SystemTemporalStability.CanSpawnNearby, 1.22.7): from this
        // level up the place is on the surface, where by day they spawn only right next to a rift.
        const int SurfaceSunLight = 16;

        readonly ICoreClientAPI capi;
        readonly StabilityInfo stability;

        public LightMeter(ICoreClientAPI capi)
        {
            this.capi = capi;
            stability = new StabilityInfo(capi);
        }

        // The block space above the surface: at the player's feet, or at the face of the block the
        // cursor points at. null: the cursor points at nothing.
        public BlockPos TargetPos(LightTarget target)
        {
            IClientPlayer player = capi.World.Player;
            if (target == LightTarget.Cursor)
            {
                BlockSelection selection = player?.CurrentBlockSelection;
                if (selection?.Position == null || selection.Face == null) return null;
                return selection.Position.AddCopy(selection.Face);
            }

            EntityPos pos = player?.Entity?.Pos;
            if (pos == null) return null;
            // Slightly above the feet: on a block a bit lower than a full one (farmland, a path)
            // the feet are still inside that block, and what counts is the space above it.
            BlockPos feet = pos.AsBlockPos;
            return new BlockPos(feet.X, (int)(pos.Y + 0.1), feet.Z, feet.dimension);
        }

        // The level is the light that is really there: with sunlight included, the brighter of the
        // block light and the sunlight at this time of day. Whether monsters can spawn is a separate
        // rule: sunlight weaker than on the surface (e.g. a cave entrance) doesn't stop them, and during
        // a temporal storm nothing does.
        public LightReading Read(BlockPos pos, bool includeSunlight)
        {
            IBlockAccessor blocks = capi.World.BlockAccessor;
            int blockLight = blocks.GetLightLevel(pos, EnumLightLevelType.OnlyBlockLight);
            bool storm = stability.StormActive();
            bool safe = !storm && blockLight * stability.LightFactor() > MaxSpawnLight;
            if (!includeSunlight) return new LightReading { Level = blockLight, Safe = safe };

            return new LightReading
            {
                Level = blocks.GetLightLevel(pos, EnumLightLevelType.MaxTimeOfDayLight),
                Safe = safe || (!storm && blocks.GetLightLevel(pos, EnumLightLevelType.OnlySunLight) >= SurfaceSunLight && IsDay(pos))
            };
        }

        // The sun above the horizon, the game's own condition for these spawns.
        bool IsDay(BlockPos pos)
        {
            IGameCalendar calendar = capi.World.Calendar;
            return calendar.GetSunPosition(pos.ToVec3d(), calendar.TotalDays).Y >= 0;
        }
    }
}
