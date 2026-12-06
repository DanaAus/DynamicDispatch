using System.Collections.Generic;
using GTA;
using GTA.Native;

namespace GTAVI_DynamicDispatch.Core
{
    public static class RelativeProtection
    {
        private static readonly HashSet<int> ProtectedModelHashes = new HashSet<int>
        {
            // Protagonists
            Game.GenerateHash("player_zero"),
            Game.GenerateHash("player_one"),
            Game.GenerateHash("player_two"),

            // Michael's family
            Game.GenerateHash("ig_amandatownley"),
            Game.GenerateHash("cs_amandatownley"),
            Game.GenerateHash("ig_jimmydisanto"),
            Game.GenerateHash("cs_jimmydisanto"),
            Game.GenerateHash("ig_tracydisanto"),
            Game.GenerateHash("cs_tracydisanto"),

            // Franklin's relatives & inner circle
            Game.GenerateHash("ig_denise"),
            Game.GenerateHash("cs_denise"),
            Game.GenerateHash("ig_lamardavis"),
            Game.GenerateHash("cs_lamardavis"),
            Game.GenerateHash("a_c_chop"),
            Game.GenerateHash("ig_tanisha"),

            // Trevor's circle & relatives
            Game.GenerateHash("ig_nervousron"),
            Game.GenerateHash("cs_nervousron"),
            Game.GenerateHash("ig_wade"),
            Game.GenerateHash("cs_wade"),
            Game.GenerateHash("ig_patricia"),
            Game.GenerateHash("ig_chef"),
            Game.GenerateHash("ig_floyd"),
            Game.GenerateHash("ig_mrsphilips"),

            // Close story allies
            Game.GenerateHash("ig_lestercrest"),
            Game.GenerateHash("cs_lestercrest"),
            Game.GenerateHash("ig_davenorton"),
            Game.GenerateHash("cs_davenorton")
        };

        public static bool IsProtectedRelativeOrAlly(Ped ped, Ped playerPed)
        {
            if (ped == null || !ped.Exists() || playerPed == null || !playerPed.Exists())
            {
                return false;
            }

            if (ProtectedModelHashes.Contains(ped.Model.Hash))
            {
                return true;
            }

            // Dynamic hangout / squad group check
            int playerGroup = Function.Call<int>(Hash.GET_PED_GROUP_INDEX, playerPed.Handle);
            if (playerGroup != 0)
            {
                int pedGroup = Function.Call<int>(Hash.GET_PED_GROUP_INDEX, ped.Handle);
                if (pedGroup == playerGroup)
                {
                    return true;
                }
            }

            // Companion (0) or Respect (1) relationship check
            int rel = Function.Call<int>(Hash.GET_RELATIONSHIP_BETWEEN_PEDS, ped.Handle, playerPed.Handle);
            return rel == 0 || rel == 1;
        }

        public static void SuppressFleeForNearbyRelatives(IReadOnlyList<Ped> nearbyRelatives)
        {
            if (nearbyRelatives == null || nearbyRelatives.Count == 0)
            {
                return;
            }

            for (int i = 0; i < nearbyRelatives.Count; i++)
            {
                Ped ped = nearbyRelatives[i];
                if (ped == null || !ped.Exists() || ped.IsDead)
                {
                    continue;
                }

                // Keep relatives calm so they don't flee from the player during Wanted/Heat
                Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, ped.Handle, 0, false);
                Function.Call(Hash.SET_PED_FLEE_ATTRIBUTES, ped.Handle, 2, false);
            }
        }
    }
}
