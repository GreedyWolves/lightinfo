using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using static LightInfo.LightInfoSystem;

namespace LightInfo
{
    public enum RoomKind { House, Cellar, Greenhouse }

    public class RoomReading
    {
        public RoomKind Kind;
        // How many times longer food lasts than in the player's inventory (always 1x).
        public double KeepsFood;
    }

    // The room at a position as the game itself detects it (RoomRegistry of vsessentialsmod, found by
    // name and read by reflection, so the mod needs no reference to VSEssentials.dll), and the food
    // spoilage rate there. Checked in the sources of 1.22.7.
    public class RoomInfo
    {
        const string RegistryName = "Vintagestory.GameContent.RoomRegistry";
        // A room next to chunks that aren't loaded yet is searched again by the game on every call.
        const long UnloadedRetryMs = 5000;

        // The fields of the game's Room object. They don't change once the room was found: the game
        // makes a new object after a change in the chunk.
        class RoomData
        {
            public int Exits, Skylight, NonSkylight, Cooling, NonCooling;
            public bool Small, FullyLoaded;
            public RoomKind Kind;
        }

        readonly ICoreClientAPI capi;
        ModSystem registry;
        MethodInfo getRoom;
        int failures;
        const int MaxFailures = 5;

        object lastRoom;
        RoomData lastData;
        BlockPos lastPos;
        long lastSearchMs;
        RoomReading lastReading;

        // The game keeps the rooms it found under the chunk of the place asked about, and after a block
        // change it forgets only those of the changed block's own chunk. A wall changed across a chunk
        // border would leave the old room until something changes in the player's chunk. So the chunks
        // a room at the changed block can reach are collected here and forgotten before the next reading.
        const int ChunkSize = GlobalConstants.ChunkSize;
        const int RoomReach = 15; // a room is up to 14 blocks long, plus its wall
        readonly HashSet<(int X, int Y, int Z)> staleChunks = new HashSet<(int X, int Y, int Z)>();
        MethodInfo forgetChunk;
        Cuboidi lastBox;
        // Whether the room tile is in use; without it block changes aren't collected.
        public bool Listening;

        public RoomInfo(ICoreClientAPI capi)
        {
            this.capi = capi;
            capi.Event.BlockChanged += OnBlockChanged;
        }

        public void Dispose()
        {
            capi.Event.BlockChanged -= OnBlockChanged;
        }

        void OnBlockChanged(BlockPos pos, Block oldBlock)
        {
            if (!Listening || pos == null || failures >= MaxFailures) return;

            // The event also comes when only the data of a block changed (a door, but also a burning
            // firepit or a chest) or it is just drawn again: this counts only in the current room.
            bool otherBlock = oldBlock != null && oldBlock.Id != capi.World.BlockAccessor.GetBlock(pos).Id;
            if (!otherBlock && !AroundLastRoom(pos)) return;

            int cx = pos.X / ChunkSize, cy = pos.Y / ChunkSize, cz = pos.Z / ChunkSize;
            for (int x = Math.Max(0, pos.X - RoomReach) / ChunkSize; x <= (pos.X + RoomReach) / ChunkSize; x++)
            {
                for (int y = Math.Max(0, pos.Y - RoomReach) / ChunkSize; y <= (pos.Y + RoomReach) / ChunkSize; y++)
                {
                    for (int z = Math.Max(0, pos.Z - RoomReach) / ChunkSize; z <= (pos.Z + RoomReach) / ChunkSize; z++)
                    {
                        // The block's own chunk is up to the game.
                        if (x != cx || y != cy || z != cz) staleChunks.Add((x, y, z));
                    }
                }
            }
        }

        // In the last room or its walls.
        bool AroundLastRoom(BlockPos pos)
            => lastBox != null
                && pos.X >= lastBox.X1 - 1 && pos.X <= lastBox.X2 + 1
                && pos.Y >= lastBox.Y1 - 1 && pos.Y <= lastBox.Y2 + 1
                && pos.Z >= lastBox.Z1 - 1 && pos.Z <= lastBox.Z2 + 1;

        // Calls the game's own handler of a changed chunk (it only uses the coordinates), which removes
        // the rooms kept for that chunk.
        void ForgetStaleChunks()
        {
            if (staleChunks.Count == 0) return;
            if (forgetChunk != null)
            {
                long started = Perf.Start();
                foreach ((int x, int y, int z) in staleChunks)
                {
                    forgetChunk.Invoke(registry, new object[] { new Vec3i(x, y, z), null, EnumChunkDirtyReason.MarkedDirty });
                }
                Perf.Stop("forget", started);
            }
            staleChunks.Clear();
        }

        // null: no closed room there, or no place (pos = null).
        public RoomReading Read(BlockPos pos)
        {
            if (pos == null || failures >= MaxFailures) return lastReading = null;
            try
            {
                // In a doorway the last reading stays, so the tile doesn't blink between two rooms.
                if (IsDoorway(pos)) return lastReading;

                RoomData room = FindRoom(pos);
                if (room == null || room.Exits > 0) return lastReading = null;
                return lastReading = new RoomReading
                {
                    Kind = room.Kind,
                    KeepsFood = 1.0 / PerishRate(pos, room)
                };
            }
            catch (Exception e)
            {
                // Most likely a game version with other names: give up after a few tries and go on
                // without the room tile.
                failures++;
                capi.Logger.Warning("[lightinfo] could not read the room ({0} of {1} tries): {2}", failures, MaxFailures,
                    (e as TargetInvocationException)?.InnerException ?? e);
                return lastReading = null;
            }
        }

        // To the game a door is a wall on every side of its block, even when open (unless the world
        // has openDoorsNotSolid on), so it finds a "room" of that single block there, cut off from
        // both sides.
        bool IsDoorway(BlockPos pos)
        {
            Block block = capi.World.BlockAccessor.GetBlock(pos);
            if (block.Id == 0) return false;
            foreach (BlockFacing facing in BlockFacing.ALLFACES)
            {
                if (block.GetRetention(pos, facing, EnumRetentionType.Heat) == 0) return false;
            }
            return true;
        }

        RoomData FindRoom(BlockPos pos)
        {
            if (registry == null)
            {
                registry = capi.ModLoader.GetModSystem(RegistryName);
                getRoom = registry?.GetType().GetMethod("GetRoomForPosition", new[] { typeof(BlockPos) });
                if (getRoom == null) throw new MissingMethodException(RegistryName, "GetRoomForPosition");
                // Missing in another game version: the room is still found, only slower to follow
                // changes across a chunk border.
                forgetChunk = registry.GetType().GetMethod("Event_ChunkDirty", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                    null, new[] { typeof(Vec3i), typeof(IWorldChunk), typeof(EnumChunkDirtyReason) }, null);
            }
            ForgetStaleChunks();

            long now = capi.ElapsedMilliseconds;
            if (lastData != null && !lastData.FullyLoaded && pos.Equals(lastPos) && now - lastSearchMs < UnloadedRetryMs)
            {
                return lastData;
            }

            // The game keeps the rooms it found per chunk, so this is a search (up to 14x14x14 blocks)
            // only at a new place or after a change in the chunk.
            long started = Perf.Start();
            object room = getRoom.Invoke(registry, new object[] { pos.Copy() });
            Perf.Stop("room", started);
            lastPos = pos.Copy();
            lastSearchMs = now;

            if (room == null)
            {
                lastRoom = null;
                lastData = null;
                lastBox = null;
            }
            else if (!ReferenceEquals(room, lastRoom))
            {
                lastData = ReadRoom(room, pos.dimension);
                lastBox = (Cuboidi)Get(room, "Location");
                lastRoom = room;
            }
            return lastData;
        }

        RoomData ReadRoom(object room, int dimension)
        {
            var data = new RoomData
            {
                Exits = (int)Get(room, "ExitCount"),
                Skylight = (int)Get(room, "SkylightCount"),
                NonSkylight = (int)Get(room, "NonSkylightCount"),
                Cooling = (int)Get(room, "CoolingWallCount"),
                NonCooling = (int)Get(room, "NonCoolingWallCount"),
                Small = (bool)Get(room, "IsSmallRoom"),
                FullyLoaded = (int)Get(room, "AnyChunkUnloaded") == 0
            };

            // Greenhouse: the game's own condition. Cellar: small enough for the game to cool the food,
            // mostly stone, soil or ceramic around, and no window. Any other closed room: a house.
            if (data.Exits > 0) return data;
            if (data.Skylight > data.NonSkylight)
            {
                data.Kind = RoomKind.Greenhouse;
            }
            else if (data.Small && data.Cooling >= data.NonCooling && !HasWindow(room, dimension))
            {
                data.Kind = RoomKind.Cellar;
            }
            else
            {
                data.Kind = RoomKind.House;
            }
            return data;
        }

        // Glass around the room: the blocks next to its cells which aren't part of it. Only for small
        // rooms (up to 7x7x7 blocks), once per room object.
        bool HasWindow(object room, int dimension)
        {
            long started = Perf.Start();
            var box = (Cuboidi)Get(room, "Location");
            var cells = (byte[])Get(room, "PosInRoom");
            // Room.Contains (1.22.7): both corners belong to the box, one bit per block.
            int sizeX = box.X2 - box.X1 + 1;
            int sizeY = box.Y2 - box.Y1 + 1;
            int sizeZ = box.Z2 - box.Z1 + 1;

            bool Inside(int x, int y, int z)
            {
                if (x < 0 || y < 0 || z < 0 || x >= sizeX || y >= sizeY || z >= sizeZ) return false;
                int index = (y * sizeZ + z) * sizeX + x;
                return (cells[index / 8] & (1 << (index % 8))) != 0;
            }

            IBlockAccessor blocks = capi.World.BlockAccessor;
            var pos = new BlockPos(dimension);
            bool found = false;
            for (int y = 0; y < sizeY && !found; y++)
            {
                for (int z = 0; z < sizeZ && !found; z++)
                {
                    for (int x = 0; x < sizeX && !found; x++)
                    {
                        if (!Inside(x, y, z)) continue;
                        foreach (BlockFacing facing in BlockFacing.ALLFACES)
                        {
                            Vec3i n = facing.Normali;
                            if (Inside(x + n.X, y + n.Y, z + n.Z)) continue;

                            // The wall is the block behind, or this block's own side (a pane at the edge).
                            pos.Set(box.X1 + x + n.X, box.Y1 + y + n.Y, box.Z1 + z + n.Z);
                            if (IsGlass(blocks, pos))
                            {
                                found = true;
                                break;
                            }
                            pos.Set(box.X1 + x, box.Y1 + y, box.Z1 + z);
                            if (IsGlass(blocks, pos) && blocks.GetBlock(pos).GetRetention(pos, facing, EnumRetentionType.Heat) != 0)
                            {
                                found = true;
                                break;
                            }
                        }
                    }
                }
            }
            Perf.Stop("window", started);
            return found;
        }

        static bool IsGlass(IBlockAccessor blocks, BlockPos pos)
            => blocks.GetBlock(pos).GetBlockMaterial(blocks, pos) == EnumBlockMaterial.Glass;

        // The same calculation as InWorldContainer.GetPerishRate (vsessentialsmod 1.22.7): the rate the
        // game shows for a container at this place, without the container's own multiplier.
        float PerishRate(BlockPos pos, RoomData room)
        {
            IBlockAccessor blocks = capi.World.BlockAccessor;
            BlockPos seaLevel = pos.Copy();
            seaLevel.Y = capi.World.SeaLevel;
            float temperature = blocks.GetClimateAt(seaLevel, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly,
                capi.World.Calendar.TotalDays).Temperature;

            float sky = (float)room.Skylight / Math.Max(1, room.Skylight + room.NonSkylight);
            float soilWeight = 0;
            if (room.Small)
            {
                soilWeight = 1 - 0.4f * sky
                    - 0.5f * GameMath.Clamp((float)room.NonCooling / Math.Max(1, room.Cooling), 0f, 1f);
            }

            float lightWeight = 0.1f;
            if (room.Small) lightWeight += 0.3f * soilWeight + 1.75f * sky;
            else if (room.Exits <= 0.1f * (room.Cooling + room.NonCooling)) lightWeight += 1.25f * sky;
            else lightWeight += 0.5f * sky;
            lightWeight = GameMath.Clamp(lightWeight, 0f, 1.5f);

            int sunlight = blocks.GetLightLevel(pos, EnumLightLevelType.OnlySunLight);
            float air = temperature + GameMath.Clamp(sunlight - 11, 0, 10) * lightWeight;
            // A cellar pulls the temperature towards 5 °C, but never makes it warmer.
            float here = Math.Min(GameMath.Lerp(air, 5f, soilWeight), air);
            return Math.Max(0.1f, Math.Min(2.4f, (float)Math.Pow(3, here / 19 - 1.2) - 0.1f));
        }
    }
}
