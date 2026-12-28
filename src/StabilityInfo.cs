using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using static LightInfo.LightInfoSystem;

namespace LightInfo
{
    // What weakens the protection of light: the player's low temporal stability and a temporal storm.
    // The storm data is SystemTemporalStability of vssurvivalmod, found by name and read by reflection,
    // so the mod needs no reference to VSSurvivalMod.dll. Checked in the sources of 1.22.7.
    public class StabilityInfo
    {
        const string SystemName = "Vintagestory.GameContent.SystemTemporalStability";
        const int MaxFailures = 5;

        readonly ICoreClientAPI capi;
        ModSystem system;
        int failures;

        public StabilityInfo(ICoreClientAPI capi)
        {
            this.capi = capi;
        }

        // The block light is multiplied by this before the game compares it with a monster's limit
        // (SystemTemporalStability.CanSpawnNearby): 1 down to 25% stability, then falling to 0.
        public double LightFactor()
        {
            if (!capi.World.Config.GetBool("temporalStability", true)) return 1;
            return Math.Min(1, 4 * capi.World.Player.Entity.WatchedAttributes.GetDouble("temporalStability", 1));
        }

        // During a storm the game spawns monsters around players without checking any light
        // (SystemTemporalStability.trySpawnForPlayer), by day and on the surface as well.
        // The server sends the storm data when a player joins and when a storm starts or ends.
        public bool StormActive()
        {
            if (failures >= MaxFailures) return false;
            try
            {
                if (system == null)
                {
                    system = capi.ModLoader.GetModSystem(SystemName);
                    if (system == null) throw new TypeLoadException(SystemName);
                }
                object data = Get(system, "StormData");
                return data != null && (bool)Get(data, "nowStormActive");
            }
            catch (Exception e)
            {
                // Most likely a game version with other names: go on without the storms.
                failures++;
                if (failures == MaxFailures)
                {
                    capi.Logger.Warning("[lightinfo] could not read the temporal storm, it won't be taken into account: {0}", e);
                }
                return false;
            }
        }
    }
}
