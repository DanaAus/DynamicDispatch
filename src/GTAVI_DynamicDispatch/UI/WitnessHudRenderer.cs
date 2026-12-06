using System;
using GTA;
using GTA.Math;
using GTA.Native;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Dispatch;

namespace GTAVI_DynamicDispatch.UI
{
    public sealed class WitnessHudRenderer
    {
        private readonly ModConfig _config;
        private Blip _witnessBlip;
        private int _witnessBlipPedHandle;

        public WitnessHudRenderer(ModConfig config)
        {
            _config = config;
        }

        public void Render(WitnessCallStateMachine callMachine)
        {
            if (callMachine == null || !callMachine.IsActive || callMachine.ActiveWitness == null || !callMachine.ActiveWitness.Exists())
            {
                RemoveWitnessBlip();
                return;
            }

            Ped witness = callMachine.ActiveWitness;
            UpdateWitnessBlip(witness, callMachine);

            if (!_config.ShowWorldIcon)
            {
                return;
            }

            Vector3 anchorPos = GetHeadAnchorPosition(witness);
            float progress = callMachine.CallProgressNormalized;
            float intimidate = callMachine.IntimidateProgress;
            bool isReacting = callMachine.State == WitnessCallState.Reacting;
            bool isUrgent = !isReacting && (callMachine.CallDurationSeconds - callMachine.CallElapsedSeconds <= 2.0f);

            // Distance-aware scale factor relative to player position
            float scale = 1.0f;
            Ped playerPed = Game.Player.Character;
            if (playerPed != null && playerPed.Exists())
            {
                float dist = playerPed.Position.DistanceTo(anchorPos);
                scale = ClampFloat(1.18f - dist * 0.012f, 0.65f, 1.15f);
            }

            int r, g, b;
            string label;
            if (intimidate > 0.05f)
            {
                r = 65;
                g = 195;
                b = 255;
                label = "STOPPING";
            }
            else if (isUrgent)
            {
                r = 240;
                g = 60;
                b = 60;
                label = "! 911 !";
            }
            else if (isReacting)
            {
                r = 250;
                g = 210;
                b = 60;
                label = "!";
            }
            else
            {
                if (progress > 0.5f)
                {
                    r = 250;
                    g = 145;
                    b = 40;
                }
                else
                {
                    r = 250;
                    g = 205;
                    b = 55;
                }

                int dotCount = ((Game.GameTime / 450) % 3) + 1;
                label = dotCount == 1 ? "911." : (dotCount == 2 ? "911.." : "911...");
            }

            Function.Call(Hash.SET_DRAW_ORIGIN, anchorPos.X, anchorPos.Y, anchorPos.Z, 0);
            try
            {
                // Outlined GTA-native text label above the bar
                float textScale = 0.34f * scale;
                Function.Call(Hash.SET_TEXT_FONT, 4);
                Function.Call(Hash.SET_TEXT_SCALE, textScale, textScale);
                Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, 245);
                Function.Call(Hash.SET_TEXT_CENTRE, true);
                Function.Call(Hash.SET_TEXT_OUTLINE);
                Function.Call(Hash.SET_TEXT_DROPSHADOW, 1, 0, 0, 0, 200);
                Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
                Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, label);
                Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, 0.0f, -0.015f * scale);

                // Sleek slim framed progress bar directly underneath
                float trackWidth = 0.044f * scale;
                float trackHeight = 0.006f * scale;
                float border = 0.002f * scale;
                float barY = 0.014f * scale;

                // Thin dark border
                Function.Call(Hash.DRAW_RECT, 0.0f, barY, trackWidth + border * 2f, trackHeight + border * 2f, 10, 12, 16, 200);
                // Track background
                Function.Call(Hash.DRAW_RECT, 0.0f, barY, trackWidth, trackHeight, 38, 42, 48, 220);

                float fill = intimidate > 0.05f ? intimidate : (isReacting ? 0.08f : progress);
                fill = ClampFloat(fill, 0.0f, 1.0f);

                if (fill > 0.005f)
                {
                    float fillWidth = trackWidth * fill;
                    float fillCenterX = -(trackWidth - fillWidth) * 0.5f;
                    Function.Call(Hash.DRAW_RECT, fillCenterX, barY, fillWidth, trackHeight, r, g, b, 245);
                }
            }
            finally
            {
                Function.Call(Hash.CLEAR_DRAW_ORIGIN);
            }
        }

        public void Cleanup()
        {
            RemoveWitnessBlip();
        }

        private static Vector3 GetHeadAnchorPosition(Ped witness)
        {
            try
            {
                Vector3 headPos = witness.Bones[Bone.SkelHead].Position;
                if (headPos.LengthSquared() > 1.0f)
                {
                    return headPos + new Vector3(0f, 0f, 0.45f);
                }
            }
            catch
            {
                // Fallback to entity position offset if bone query fails
            }

            return witness.Position + new Vector3(0f, 0f, 1.30f);
        }

        private void UpdateWitnessBlip(Ped witness, WitnessCallStateMachine callMachine)
        {
            if (!_config.ShowWitnessBlip)
            {
                RemoveWitnessBlip();
                return;
            }

            if (_witnessBlip == null || !_witnessBlip.Exists() || _witnessBlipPedHandle != witness.Handle)
            {
                RemoveWitnessBlip();
                _witnessBlip = witness.AddBlip();
                _witnessBlipPedHandle = witness.Handle;
                if (_witnessBlip != null && _witnessBlip.Exists())
                {
                    _witnessBlip.Scale = 0.8f;
                    _witnessBlip.IsShortRange = false;
                    _witnessBlip.IsFlashing = true;
                    _witnessBlip.Name = "911 Witness";
                }
            }

            if (_witnessBlip != null && _witnessBlip.Exists())
            {
                bool urgent = callMachine.State == WitnessCallState.Dialing &&
                              (callMachine.CallDurationSeconds - callMachine.CallElapsedSeconds <= 2.0f);
                _witnessBlip.Color = urgent ? BlipColor.Red : BlipColor.Yellow;
            }
        }

        private void RemoveWitnessBlip()
        {
            if (_witnessBlip != null)
            {
                if (_witnessBlip.Exists())
                {
                    _witnessBlip.Delete();
                }
                _witnessBlip = null;
            }
            _witnessBlipPedHandle = 0;
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
