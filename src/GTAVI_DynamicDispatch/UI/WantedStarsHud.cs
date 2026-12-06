using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using GTA;
using GTA.Math;
using GTA.Native;
using GTA.UI;
using GTAVI_DynamicDispatch.Config;
using GTAVI_DynamicDispatch.Detection;
using GTAVI_DynamicDispatch.Dispatch;
using GTAVI_DynamicDispatch.Models;

namespace GTAVI_DynamicDispatch.UI
{
    public sealed class WantedStarsHud
    {
        private const string DictCommonMenu = "commonmenu";
        private const string StarSpriteName = "shop_new_star";

        private readonly ModConfig _config;
        private readonly List<string> _traceLabels = new List<string>(5);

        private bool _texturesInitialized;
        private bool _useCustomSprites;
        private CustomSprite _redStarSprite;
        private CustomSprite _outlinedStarSprite;
        private CustomSprite _emptyStarSprite;

        public WantedStarsHud(ModConfig config)
        {
            _config = config;
        }

        public void Render(
            HeatManager heatManager,
            InvestigationManager investigation,
            SurveillanceManager surveillance,
            bool copHasRecentLos)
        {
            if (surveillance != null && surveillance.IsScanning && _config.ShowCctvScanIndicator)
            {
                RenderSurveillanceScan(surveillance);
            }

            if (!_config.UseCustomWantedStars)
            {
                return;
            }

            if (_config.TrainerCompatibility && Function.Call<int>(Hash.GET_MAX_WANTED_LEVEL) <= 0)
            {
                return;
            }

            int vanillaStars = Game.Player.WantedLevel;
            bool heatActive = heatManager != null && heatManager.State.IsActive;
            bool invActive = investigation != null && investigation.IsActive;

            if (vanillaStars <= 0 && !heatActive && !invActive)
            {
                return;
            }

            // Hide vanilla HUD component 1 (Wanted Stars) and draw our two-variant stars instead
            Function.Call(Hash.HIDE_HUD_COMPONENT_THIS_FRAME, 1);

            EnsureStarSpritesInitialized();

            int activeStars = vanillaStars;
            if (vanillaStars <= 0)
            {
                if (heatActive && heatManager.State.HeatStars > activeStars)
                {
                    activeStars = heatManager.State.HeatStars;
                }
                if (invActive && investigation.ReportedSeverity > activeStars)
                {
                    activeStars = investigation.ReportedSeverity;
                }
            }
            if (activeStars < 1) activeStars = 1;
            if (activeStars > 5) activeStars = 5;

            bool copsSurrounding = heatActive && heatManager.State.CopsNearbyOrSurrounding;
            bool hasTraces = heatActive && heatManager.State.ActiveMatchingTraces != PoliceEvidenceFlags.None;
            bool exposedInPublic = heatActive && (heatManager.State.PlayerExposedInPublic || copsSurrounding);

            bool useRedVariant;
            bool shouldPulse;

            if (vanillaStars > 0)
            {
                // During active chase: Solid Red while cops have LOS or surround player; Flashing Outlined while shaking off cops
                bool shakingOffCops = !copHasRecentLos && !copsSurrounding;
                useRedVariant = !shakingOffCops;
                shouldPulse = shakingOffCops;
            }
            else
            {
                // Post-escape Heat / Investigation: Red when cops nearby or matching traces while exposed; Steady Outlined when disguised/hidden
                useRedVariant = copsSurrounding || (hasTraces && exposedInPublic);
                shouldPulse = invActive;
            }

            // Crisp vanilla 500ms square-wave blinking (no smooth sine fade)
            bool blinkOff = shouldPulse && ((Game.GameTime / 500) % 2 == 1);
            const int starAlpha = 250;

            float safeZone = Function.Call<float>(Hash.GET_SAFE_ZONE_SIZE);
            float safeMargin = (1.0f - safeZone) * 0.5f;
            float rightEdgeX = 1.0f - safeMargin - 0.010f;
            float topY = safeMargin + 0.052f;

            if (_useCustomSprites)
            {
                RenderHighResCustomStars(activeStars, useRedVariant, blinkOff, starAlpha, safeMargin);
            }
            else
            {
                RenderFallbackNativeStars(activeStars, useRedVariant, blinkOff, starAlpha, rightEdgeX, topY);
            }

            // Larger, high-contrast vertical list of active police evidence traces (no countdown timer)
            if (_config.ShowEvidenceTraceList && heatActive)
            {
                bool isLockdown = heatManager.State.IsMapWideLockdown;
                CollectTraceLabels(heatManager.State.ActiveMatchingTraces);

                if (isLockdown || _traceLabels.Count > 0)
                {
                    float starBandNorm = _config.WantedStarScale * 0.52f;
                    float listStartY = topY + starBandNorm * 0.68f;

                    float itemScale = _config.TraceListTextScale;
                    float headerScale = itemScale * 0.82f;
                    float lockdownScale = itemScale * 1.05f;

                    float lockdownStep = itemScale * 0.078f;
                    float headerStep = itemScale * 0.062f;
                    float itemStep = itemScale * 0.072f;

                    float totalHeight = 0f;
                    if (isLockdown) totalHeight += lockdownStep;
                    if (_traceLabels.Count > 0)
                    {
                        totalHeight += headerStep + _traceLabels.Count * itemStep;
                    }

                    // Subtle dark translucent backing pill so text pops over sunlit walls and bright sky
                    float boxW = 0.095f * (itemScale / 0.46f);
                    float boxH = totalHeight + 0.012f;
                    float boxCenterX = rightEdgeX - boxW * 0.5f + 0.004f;
                    float boxCenterY = listStartY + totalHeight * 0.5f + 0.002f;
                    Function.Call(Hash.DRAW_RECT, boxCenterX, boxCenterY, boxW, boxH, 10, 12, 16, 145);

                    float listY = listStartY;
                    if (isLockdown)
                    {
                        DrawRightAlignedText("LOCKDOWN", rightEdgeX, listY, lockdownScale, 250, 65, 65, 255);
                        listY += lockdownStep;
                    }

                    if (_traceLabels.Count > 0)
                    {
                        DrawRightAlignedText("TRACES", rightEdgeX, listY, headerScale, 245, 225, 145, 245);
                        listY += headerStep;

                        int itemR = useRedVariant ? 250 : 242;
                        int itemG = useRedVariant ? 75 : 245;
                        int itemB = useRedVariant ? 75 : 250;

                        for (int i = 0; i < _traceLabels.Count; i++)
                        {
                            DrawRightAlignedText(_traceLabels[i], rightEdgeX, listY, itemScale, itemR, itemG, itemB, 255);
                            listY += itemStep;
                        }
                    }
                }
            }
        }

        private void RenderHighResCustomStars(int activeStars, bool useRedVariant, bool blinkOff, int starAlpha, float safeMargin)
        {
            float scaledWidth = Screen.ScaledWidth;
            if (scaledWidth < 640f) scaledWidth = 1280f;

            float rightEdgePx = scaledWidth * (1.0f - safeMargin - 0.010f);
            float topYPx = 720.0f * (safeMargin + 0.052f);
            float starSizePx = 720.0f * (_config.WantedStarScale * 0.52f);
            float spacingPx = starSizePx * 1.06f;

            int clampedAlpha = starAlpha < 0 ? 0 : (starAlpha > 255 ? 255 : starAlpha);
            SizeF size = new SizeF(starSizePx, starSizePx);
            Color activeColor = Color.FromArgb(clampedAlpha, 255, 255, 255);
            Color emptyColor = Color.FromArgb(200, 255, 255, 255);

            for (int i = 0; i < 5; i++)
            {
                float x = rightEdgePx - i * spacingPx - starSizePx * 0.5f;
                bool isLit = i < activeStars;
                bool showLit = isLit && !blinkOff;

                CustomSprite sprite = !showLit
                    ? _emptyStarSprite
                    : (useRedVariant ? _redStarSprite : _outlinedStarSprite);

                if (sprite == null)
                {
                    continue;
                }

                sprite.Position = new PointF(x, topYPx);
                sprite.Size = size;
                sprite.Color = showLit ? activeColor : emptyColor;
                sprite.ScaledDraw();
            }
        }

        private void RenderFallbackNativeStars(int activeStars, bool useRedVariant, bool blinkOff, int starAlpha, float rightEdgeX, float topY)
        {
            if (!Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, DictCommonMenu))
            {
                Function.Call(Hash.REQUEST_STREAMED_TEXTURE_DICT, DictCommonMenu, false);
            }

            float aspect = Screen.AspectRatio;
            if (aspect < 0.5f) aspect = 16f / 9f;

            float starSizeY = _config.WantedStarScale;
            float starSizeX = starSizeY / aspect;
            float spacingX = starSizeX * 0.50f;
            bool hasDict = Function.Call<bool>(Hash.HAS_STREAMED_TEXTURE_DICT_LOADED, DictCommonMenu);

            for (int i = 0; i < 5; i++)
            {
                float x = rightEdgeX - i * spacingX - starSizeX * 0.5f;
                bool isLit = i < activeStars;
                bool showLit = isLit && !blinkOff;

                if (!hasDict)
                {
                    if (showLit)
                    {
                        int r = useRedVariant ? 235 : 240;
                        int g = useRedVariant ? 45 : 242;
                        int b = useRedVariant ? 45 : 246;
                        Function.Call(Hash.DRAW_RECT, x, topY, starSizeX * 0.40f, starSizeY * 0.40f, r, g, b, starAlpha);
                    }
                    continue;
                }

                if (!showLit)
                {
                    Function.Call(Hash.DRAW_SPRITE, DictCommonMenu, StarSpriteName, x, topY, starSizeX, starSizeY, 0.0f, 15, 17, 22, 110);
                    continue;
                }

                if (useRedVariant)
                {
                    Function.Call(Hash.DRAW_SPRITE, DictCommonMenu, StarSpriteName, x, topY, starSizeX * 1.18f, starSizeY * 1.18f, 0.0f, 12, 12, 15, starAlpha);
                    Function.Call(Hash.DRAW_SPRITE, DictCommonMenu, StarSpriteName, x, topY, starSizeX, starSizeY, 0.0f, 235, 45, 45, starAlpha);
                }
                else
                {
                    Function.Call(Hash.DRAW_SPRITE, DictCommonMenu, StarSpriteName, x, topY, starSizeX * 1.18f, starSizeY * 1.18f, 0.0f, 238, 242, 248, starAlpha);
                    Function.Call(Hash.DRAW_SPRITE, DictCommonMenu, StarSpriteName, x, topY, starSizeX * 0.68f, starSizeY * 0.68f, 0.0f, 18, 20, 26, 235);
                }
            }
        }

        private void EnsureStarSpritesInitialized()
        {
            if (_texturesInitialized)
            {
                return;
            }
            _texturesInitialized = true;

            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "GTAVI_DynamicDispatch");
                Directory.CreateDirectory(dir);

                string redPath = Path.Combine(dir, "star_red_v3.png");
                string outlinedPath = Path.Combine(dir, "star_outlined_v3.png");
                string emptyPath = Path.Combine(dir, "star_empty_v3.png");

                EnsureStarPng(redPath, isOutlined: false, isEmpty: false);
                EnsureStarPng(outlinedPath, isOutlined: true, isEmpty: false);
                EnsureStarPng(emptyPath, isOutlined: false, isEmpty: true);

                _redStarSprite = new CustomSprite(redPath, new SizeF(32f, 32f), PointF.Empty, Color.White, 0f, centered: true);
                _outlinedStarSprite = new CustomSprite(outlinedPath, new SizeF(32f, 32f), PointF.Empty, Color.White, 0f, centered: true);
                _emptyStarSprite = new CustomSprite(emptyPath, new SizeF(32f, 32f), PointF.Empty, Color.White, 0f, centered: true);
                _useCustomSprites = true;
            }
            catch
            {
                _useCustomSprites = false;
            }
        }

        private static void EnsureStarPng(string path, bool isOutlined, bool isEmpty)
        {
            if (File.Exists(path))
            {
                var info = new FileInfo(path);
                if (info.Length > 256)
                {
                    return;
                }
            }

            const int size = 256;
            PointF[] starPoints = BuildStarPolygon(128f, 128f, 108f, 44f);

            using (var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (Graphics g = Graphics.FromImage(bmp))
            using (var gp = new GraphicsPath())
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;

                gp.AddPolygon(starPoints);

                if (isEmpty)
                {
                    using (var fill = new SolidBrush(Color.FromArgb(135, 18, 20, 26)))
                    using (var border = new Pen(Color.FromArgb(175, 8, 10, 14), 10f) { LineJoin = LineJoin.Round })
                    {
                        g.DrawPath(border, gp);
                        g.FillPath(fill, gp);
                    }
                }
                else if (isOutlined)
                {
                    // Dark translucent hollow interior + crisp outer dark rim + bright white/silver outline
                    using (var innerFill = new SolidBrush(Color.FromArgb(180, 18, 20, 26)))
                    using (var darkRim = new Pen(Color.FromArgb(245, 10, 12, 16), 24f) { LineJoin = LineJoin.Round })
                    using (var whiteStroke = new Pen(Color.FromArgb(255, 242, 245, 250), 14f) { LineJoin = LineJoin.Round })
                    {
                        g.DrawPath(darkRim, gp);
                        g.FillPath(innerFill, gp);
                        g.DrawPath(whiteStroke, gp);
                    }
                }
                else
                {
                    // Solid GTA Red star with sharp dark outline
                    using (var fill = new SolidBrush(Color.FromArgb(255, 235, 45, 45)))
                    using (var border = new Pen(Color.FromArgb(250, 12, 12, 16), 16f) { LineJoin = LineJoin.Round })
                    {
                        g.DrawPath(border, gp);
                        g.FillPath(fill, gp);
                    }
                }

                bmp.Save(path, ImageFormat.Png);
            }
        }

        private static PointF[] BuildStarPolygon(float cx, float cy, float outerRadius, float innerRadius)
        {
            var pts = new PointF[10];
            double angle = -Math.PI / 2.0; // Start at top point
            double step = Math.PI / 5.0;

            for (int i = 0; i < 10; i++)
            {
                float r = (i % 2 == 0) ? outerRadius : innerRadius;
                pts[i] = new PointF(
                    cx + (float)(Math.Cos(angle) * r),
                    cy + (float)(Math.Sin(angle) * r));
                angle += step;
            }
            return pts;
        }

        private void CollectTraceLabels(PoliceEvidenceFlags flags)
        {
            _traceLabels.Clear();
            if ((flags & PoliceEvidenceFlags.Face) != 0) _traceLabels.Add("FACE");
            if ((flags & PoliceEvidenceFlags.Haircut) != 0) _traceLabels.Add("HAIRCUT");
            if ((flags & PoliceEvidenceFlags.Outfit) != 0) _traceLabels.Add("OUTFIT");
            if ((flags & PoliceEvidenceFlags.Mask) != 0) _traceLabels.Add("MASK");
            if ((flags & PoliceEvidenceFlags.Vehicle) != 0) _traceLabels.Add("VEHICLE");
        }

        private static void DrawRightAlignedText(string text, float rightEdgeX, float y, float scale, int r, int g, int b, int a)
        {
            Function.Call(Hash.SET_TEXT_FONT, 4);
            Function.Call(Hash.SET_TEXT_SCALE, scale, scale);
            Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, a);
            Function.Call(Hash.SET_TEXT_RIGHT_JUSTIFY, true);
            Function.Call(Hash.SET_TEXT_WRAP, 0.0f, rightEdgeX);
            Function.Call(Hash.SET_TEXT_OUTLINE);
            Function.Call(Hash.SET_TEXT_DROPSHADOW, 1, 0, 0, 0, 220);
            Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
            Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, text);
            Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, rightEdgeX, y);
        }

        private static void RenderSurveillanceScan(SurveillanceManager surveillance)
        {
            Vector3 pos = surveillance.ActiveScanPosition + new Vector3(0f, 0f, 0.45f);
            float progress = surveillance.ScanProgressNormalized;
            bool isAlpr = surveillance.IsActiveScanAlpr;

            string label = isAlpr ? "ALPR PLATE SCAN" : "CCTV RECORDING";
            int r = isAlpr ? 245 : 240;
            int g = isAlpr ? 150 : 65;
            int b = isAlpr ? 40 : 65;

            Function.Call(Hash.SET_DRAW_ORIGIN, pos.X, pos.Y, pos.Z, 0);
            try
            {
                Function.Call(Hash.SET_TEXT_FONT, 4);
                Function.Call(Hash.SET_TEXT_SCALE, 0.28f, 0.28f);
                Function.Call(Hash.SET_TEXT_COLOUR, r, g, b, 240);
                Function.Call(Hash.SET_TEXT_CENTRE, true);
                Function.Call(Hash.SET_TEXT_OUTLINE);
                Function.Call(Hash.SET_TEXT_DROPSHADOW, 1, 0, 0, 0, 200);
                Function.Call(Hash.BEGIN_TEXT_COMMAND_DISPLAY_TEXT, "STRING");
                Function.Call(Hash.ADD_TEXT_COMPONENT_SUBSTRING_PLAYER_NAME, label);
                Function.Call(Hash.END_TEXT_COMMAND_DISPLAY_TEXT, 0.0f, -0.014f);

                const float trackWidth = 0.048f;
                const float trackHeight = 0.0055f;
                const float barY = 0.010f;

                Function.Call(Hash.DRAW_RECT, 0.0f, barY, trackWidth + 0.003f, trackHeight + 0.003f, 10, 12, 16, 200);
                Function.Call(Hash.DRAW_RECT, 0.0f, barY, trackWidth, trackHeight, 38, 42, 48, 220);

                if (progress > 0.01f)
                {
                    float fillWidth = trackWidth * progress;
                    float fillCenterX = -(trackWidth - fillWidth) * 0.5f;
                    Function.Call(Hash.DRAW_RECT, fillCenterX, barY, fillWidth, trackHeight, r, g, b, 245);
                }
            }
            finally
            {
                Function.Call(Hash.CLEAR_DRAW_ORIGIN);
            }
        }
    }
}
