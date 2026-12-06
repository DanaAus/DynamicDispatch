using System;
using System.IO;
using GTA;

namespace GTAVI_DynamicDispatch.Config
{
    public sealed class ModConfig
    {
        // [General]
        public bool Enabled { get; private set; } = true;
        public bool PauseDuringMissions { get; private set; } = true;
        public bool DebugLogging { get; private set; } = false;
        public bool EnableAudioCues { get; private set; } = true;
        public bool TrainerCompatibility { get; private set; } = true;

        // [Detection]
        public int ScanIntervalMs { get; private set; } = 200;
        public float UnsuppressedGunRadius { get; private set; } = 70.0f;
        public float SuppressedGunRadius { get; private set; } = 20.0f;
        public float ExplosionRadius { get; private set; } = 80.0f;
        public float CarjackRadius { get; private set; } = 40.0f;
        public float MeleeRadius { get; private set; } = 35.0f;
        public float BrandishingRadius { get; private set; } = 30.0f;
        public float RecklessCollisionRadius { get; private set; } = 45.0f;
        public float BrandishingHoldSeconds { get; private set; } = 0.8f;
        public float RecklessMinSpeedMps { get; private set; } = 18.0f;
        public float RecklessSpeedDropMps { get; private set; } = 10.0f;
        public float VisionConeDotThreshold { get; private set; } = 0.30f;
        public float SuppressedVisionConeDotThreshold { get; private set; } = 0.45f;
        public float DirectCopDetectionRadius { get; private set; } = 50.0f;

        // [WitnessCall]
        public float CallDurationSeconds { get; private set; } = 6.5f;
        public float ViolentStepBackSeconds { get; private set; } = 3.0f;
        public float IntimidateDistance { get; private set; } = 15.0f;
        public float IntimidateHoldSeconds { get; private set; } = 0.75f;
        public float IntimidatedCooldownSeconds { get; private set; } = 60.0f;
        public float HandoffCooldownSeconds { get; private set; } = 1.5f;
        public float OnSceneInstantPursuitRadius { get; private set; } = 35.0f;
        public float RunningCallerMoveRate { get; private set; } = 0.85f;
        public float VehicleWitnessCityChance { get; private set; } = 0.45f;
        public float VehicleWitnessHighwayChance { get; private set; } = 0.15f;
        public float SoloCrashCuriosityRadius { get; private set; } = 18.0f;

        // [Investigation]
        public float SearchDurationSeconds { get; private set; } = 60.0f;
        public float SearchBlipRadius { get; private set; } = 65.0f;
        public int DispatchUnitsCount { get; private set; } = 2;
        public float CopSpotRadius { get; private set; } = 45.0f;
        public float CopCloseSpotRadius { get; private set; } = 16.0f;
        public float CopVisionDotThreshold { get; private set; } = 0.35f;
        public float FallbackSpawnDelaySeconds { get; private set; } = 6.0f;

        // [Heat]
        public float MaxHeatDurationSeconds { get; private set; } = 900.0f;
        public float HeatBaseSeconds1Star { get; private set; } = 150.0f;
        public float HeatBaseSeconds2Star { get; private set; } = 300.0f;
        public float HeatBaseSeconds3Star { get; private set; } = 480.0f;
        public float HeatBaseSeconds4Star { get; private set; } = 660.0f;
        public float HeatBaseSeconds5Star { get; private set; } = 900.0f;
        public float HeatAddMinorCrimeSeconds { get; private set; } = 25.0f;
        public float HeatAddGunfireSeconds { get; private set; } = 35.0f;
        public float HeatAddPedInjuredSeconds { get; private set; } = 20.0f;
        public float HeatAddCivilianKillSeconds { get; private set; } = 50.0f;
        public float HeatAddCopKillSeconds { get; private set; } = 90.0f;
        public float HeatAddVehicleDamageSeconds { get; private set; } = 45.0f;
        public float HeatAddExplosionSeconds { get; private set; } = 75.0f;
        public float HeatRadius1Star { get; private set; } = 200.0f;
        public float HeatRadius2Star { get; private set; } = 320.0f;
        public float HeatRadius3Star { get; private set; } = 450.0f;
        public float HeatRadius4Star { get; private set; } = 600.0f;
        public float DisguisedDecayMultiplier { get; private set; } = 1.75f;
        public int CrowdPedThreshold { get; private set; } = 6;
        public float PublicBoloRecognitionRadius { get; private set; } = 18.0f;
        public float PublicBoloIntervalSeconds { get; private set; } = 3.0f;
        public int MaxHeatPatrolVehicles { get; private set; } = 3;
        public float PatrolSpawnIntervalSeconds { get; private set; } = 18.0f;
        public float CopsSurroundingRadius { get; private set; } = 55.0f;

        // [Surveillance]
        public bool EnableCctv { get; private set; } = true;
        public bool EnableAlpr { get; private set; } = true;
        public float CctvScanRadius { get; private set; } = 30.0f;
        public float TrafficCamScanRadius { get; private set; } = 40.0f;
        public float AlprCruiserScanRadius { get; private set; } = 35.0f;
        public float CctvScanDurationSeconds { get; private set; } = 2.0f;

        // [Identity]
        public float UnmaskedWitnessIdChance { get; private set; } = 0.65f;
        public float MaskedWitnessIdChance { get; private set; } = 0.12f;
        public float CctvUnmaskedIdChance { get; private set; } = 0.85f;
        public float CctvMaskedIdChance { get; private set; } = 0.20f;
        public float CrimeSceneForensicIdChance { get; private set; } = 0.35f;
        public float AlprIdChance { get; private set; } = 0.80f;
        public float DisguisedCopSpotMultiplier { get; private set; } = 0.35f;

        // [HUD]
        public bool ShowWorldIcon { get; private set; } = true;
        public bool ShowWitnessBlip { get; private set; } = true;
        public bool ShowSearchZoneBlip { get; private set; } = true;
        public bool UseCustomWantedStars { get; private set; } = true;
        public float WantedStarScale { get; private set; } = 0.078f;
        public bool ShowEvidenceTraceList { get; private set; } = true;
        public float TraceListTextScale { get; private set; } = 0.46f;
        public bool ShowHeatZoneBlip { get; private set; } = true;
        public bool ShowCctvScanIndicator { get; private set; } = true;

        public static ModConfig Load(string scriptFilename)
        {
            var config = new ModConfig();
            string iniPath = ResolveIniPath(scriptFilename);
            if (string.IsNullOrEmpty(iniPath) || !File.Exists(iniPath))
            {
                return config;
            }

            try
            {
                ScriptSettings settings = ScriptSettings.Load(iniPath);
                if (settings == null)
                {
                    return config;
                }

                // [General]
                config.Enabled = settings.GetValue("General", "Enabled", config.Enabled);
                config.PauseDuringMissions = settings.GetValue("General", "PauseDuringMissions", config.PauseDuringMissions);
                config.DebugLogging = settings.GetValue("General", "DebugLogging", config.DebugLogging);
                config.EnableAudioCues = settings.GetValue("General", "EnableAudioCues", config.EnableAudioCues);
                config.TrainerCompatibility = settings.GetValue("General", "TrainerCompatibility", config.TrainerCompatibility);

                // [Detection]
                config.ScanIntervalMs = ClampInt(settings.GetValue("Detection", "ScanIntervalMs", config.ScanIntervalMs), 50, 1000);
                config.UnsuppressedGunRadius = ClampFloat(settings.GetValue("Detection", "UnsuppressedGunRadius", config.UnsuppressedGunRadius), 10f, 200f);
                config.SuppressedGunRadius = ClampFloat(settings.GetValue("Detection", "SuppressedGunRadius", config.SuppressedGunRadius), 5f, 120f);
                config.ExplosionRadius = ClampFloat(settings.GetValue("Detection", "ExplosionRadius", config.ExplosionRadius), 15f, 250f);
                config.CarjackRadius = ClampFloat(settings.GetValue("Detection", "CarjackRadius", config.CarjackRadius), 10f, 150f);
                config.MeleeRadius = ClampFloat(settings.GetValue("Detection", "MeleeRadius", config.MeleeRadius), 10f, 150f);
                config.BrandishingRadius = ClampFloat(settings.GetValue("Detection", "BrandishingRadius", config.BrandishingRadius), 5f, 120f);
                config.RecklessCollisionRadius = ClampFloat(settings.GetValue("Detection", "RecklessCollisionRadius", config.RecklessCollisionRadius), 10f, 150f);
                config.BrandishingHoldSeconds = ClampFloat(settings.GetValue("Detection", "BrandishingHoldSeconds", config.BrandishingHoldSeconds), 0.2f, 5.0f);
                config.RecklessMinSpeedMps = ClampFloat(settings.GetValue("Detection", "RecklessMinSpeedMps", config.RecklessMinSpeedMps), 5f, 80f);
                config.RecklessSpeedDropMps = ClampFloat(settings.GetValue("Detection", "RecklessSpeedDropMps", config.RecklessSpeedDropMps), 3f, 50f);
                config.VisionConeDotThreshold = ClampFloat(settings.GetValue("Detection", "VisionConeDotThreshold", config.VisionConeDotThreshold), -1.0f, 0.95f);
                config.SuppressedVisionConeDotThreshold = ClampFloat(settings.GetValue("Detection", "SuppressedVisionConeDotThreshold", config.SuppressedVisionConeDotThreshold), 0.0f, 0.95f);
                config.DirectCopDetectionRadius = ClampFloat(settings.GetValue("Detection", "DirectCopDetectionRadius", config.DirectCopDetectionRadius), 10f, 150f);

                // [WitnessCall]
                config.CallDurationSeconds = ClampFloat(settings.GetValue("WitnessCall", "CallDurationSeconds", config.CallDurationSeconds), 3.0f, 15.0f);
                config.ViolentStepBackSeconds = ClampFloat(settings.GetValue("WitnessCall", "ViolentStepBackSeconds", config.ViolentStepBackSeconds), 0.0f, 6.0f);
                config.IntimidateDistance = ClampFloat(settings.GetValue("WitnessCall", "IntimidateDistance", config.IntimidateDistance), 3.0f, 40.0f);
                config.IntimidateHoldSeconds = ClampFloat(settings.GetValue("WitnessCall", "IntimidateHoldSeconds", config.IntimidateHoldSeconds), 0.1f, 3.0f);
                config.IntimidatedCooldownSeconds = ClampFloat(settings.GetValue("WitnessCall", "IntimidatedCooldownSeconds", config.IntimidatedCooldownSeconds), 5.0f, 300.0f);
                config.HandoffCooldownSeconds = ClampFloat(settings.GetValue("WitnessCall", "HandoffCooldownSeconds", config.HandoffCooldownSeconds), 0.2f, 10.0f);
                config.OnSceneInstantPursuitRadius = ClampFloat(settings.GetValue("WitnessCall", "OnSceneInstantPursuitRadius", config.OnSceneInstantPursuitRadius), 10f, 100f);
                config.RunningCallerMoveRate = ClampFloat(settings.GetValue("WitnessCall", "RunningCallerMoveRate", config.RunningCallerMoveRate), 0.5f, 1.1f);
                config.VehicleWitnessCityChance = ClampFloat(settings.GetValue("WitnessCall", "VehicleWitnessCityChance", config.VehicleWitnessCityChance), 0.0f, 1.0f);
                config.VehicleWitnessHighwayChance = ClampFloat(settings.GetValue("WitnessCall", "VehicleWitnessHighwayChance", config.VehicleWitnessHighwayChance), 0.0f, 1.0f);
                config.SoloCrashCuriosityRadius = ClampFloat(settings.GetValue("WitnessCall", "SoloCrashCuriosityRadius", config.SoloCrashCuriosityRadius), 5.0f, 40.0f);

                // [Investigation]
                config.SearchDurationSeconds = ClampFloat(settings.GetValue("Investigation", "SearchDurationSeconds", config.SearchDurationSeconds), 10.0f, 180.0f);
                config.SearchBlipRadius = ClampFloat(settings.GetValue("Investigation", "SearchBlipRadius", config.SearchBlipRadius), 20.0f, 200.0f);
                config.DispatchUnitsCount = ClampInt(settings.GetValue("Investigation", "DispatchUnitsCount", config.DispatchUnitsCount), 1, 6);
                config.CopSpotRadius = ClampFloat(settings.GetValue("Investigation", "CopSpotRadius", config.CopSpotRadius), 10.0f, 120.0f);
                config.CopCloseSpotRadius = ClampFloat(settings.GetValue("Investigation", "CopCloseSpotRadius", config.CopCloseSpotRadius), 3.0f, 40.0f);
                config.CopVisionDotThreshold = ClampFloat(settings.GetValue("Investigation", "CopVisionDotThreshold", config.CopVisionDotThreshold), -1.0f, 0.95f);
                config.FallbackSpawnDelaySeconds = ClampFloat(settings.GetValue("Investigation", "FallbackSpawnDelaySeconds", config.FallbackSpawnDelaySeconds), 1.0f, 25.0f);

                // [Heat]
                config.MaxHeatDurationSeconds = ClampFloat(settings.GetValue("Heat", "MaxHeatDurationSeconds", config.MaxHeatDurationSeconds), 60.0f, 900.0f);
                config.HeatBaseSeconds1Star = ClampFloat(settings.GetValue("Heat", "HeatBaseSeconds1Star", config.HeatBaseSeconds1Star), 30.0f, config.MaxHeatDurationSeconds);
                config.HeatBaseSeconds2Star = ClampFloat(settings.GetValue("Heat", "HeatBaseSeconds2Star", config.HeatBaseSeconds2Star), 30.0f, config.MaxHeatDurationSeconds);
                config.HeatBaseSeconds3Star = ClampFloat(settings.GetValue("Heat", "HeatBaseSeconds3Star", config.HeatBaseSeconds3Star), 60.0f, config.MaxHeatDurationSeconds);
                config.HeatBaseSeconds4Star = ClampFloat(settings.GetValue("Heat", "HeatBaseSeconds4Star", config.HeatBaseSeconds4Star), 60.0f, config.MaxHeatDurationSeconds);
                config.HeatBaseSeconds5Star = ClampFloat(settings.GetValue("Heat", "HeatBaseSeconds5Star", config.HeatBaseSeconds5Star), 60.0f, config.MaxHeatDurationSeconds);
                config.HeatAddMinorCrimeSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddMinorCrimeSeconds", config.HeatAddMinorCrimeSeconds), 0.0f, 300.0f);
                config.HeatAddGunfireSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddGunfireSeconds", config.HeatAddGunfireSeconds), 0.0f, 300.0f);
                config.HeatAddPedInjuredSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddPedInjuredSeconds", config.HeatAddPedInjuredSeconds), 0.0f, 300.0f);
                config.HeatAddCivilianKillSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddCivilianKillSeconds", config.HeatAddCivilianKillSeconds), 0.0f, 300.0f);
                config.HeatAddCopKillSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddCopKillSeconds", config.HeatAddCopKillSeconds), 0.0f, 300.0f);
                config.HeatAddVehicleDamageSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddVehicleDamageSeconds", config.HeatAddVehicleDamageSeconds), 0.0f, 300.0f);
                config.HeatAddExplosionSeconds = ClampFloat(settings.GetValue("Heat", "HeatAddExplosionSeconds", config.HeatAddExplosionSeconds), 0.0f, 300.0f);
                config.HeatRadius1Star = ClampFloat(settings.GetValue("Heat", "HeatRadius1Star", config.HeatRadius1Star), 80.0f, 1000.0f);
                config.HeatRadius2Star = ClampFloat(settings.GetValue("Heat", "HeatRadius2Star", config.HeatRadius2Star), 120.0f, 1200.0f);
                config.HeatRadius3Star = ClampFloat(settings.GetValue("Heat", "HeatRadius3Star", config.HeatRadius3Star), 160.0f, 1500.0f);
                config.HeatRadius4Star = ClampFloat(settings.GetValue("Heat", "HeatRadius4Star", config.HeatRadius4Star), 200.0f, 2000.0f);
                config.DisguisedDecayMultiplier = ClampFloat(settings.GetValue("Heat", "DisguisedDecayMultiplier", config.DisguisedDecayMultiplier), 1.0f, 5.0f);
                config.CrowdPedThreshold = ClampInt(settings.GetValue("Heat", "CrowdPedThreshold", config.CrowdPedThreshold), 2, 30);
                config.PublicBoloRecognitionRadius = ClampFloat(settings.GetValue("Heat", "PublicBoloRecognitionRadius", config.PublicBoloRecognitionRadius), 5.0f, 45.0f);
                config.PublicBoloIntervalSeconds = ClampFloat(settings.GetValue("Heat", "PublicBoloIntervalSeconds", config.PublicBoloIntervalSeconds), 1.0f, 15.0f);
                config.MaxHeatPatrolVehicles = ClampInt(settings.GetValue("Heat", "MaxHeatPatrolVehicles", config.MaxHeatPatrolVehicles), 0, 8);
                config.PatrolSpawnIntervalSeconds = ClampFloat(settings.GetValue("Heat", "PatrolSpawnIntervalSeconds", config.PatrolSpawnIntervalSeconds), 6.0f, 60.0f);
                config.CopsSurroundingRadius = ClampFloat(settings.GetValue("Heat", "CopsSurroundingRadius", config.CopsSurroundingRadius), 15.0f, 150.0f);

                // [Surveillance]
                config.EnableCctv = settings.GetValue("Surveillance", "EnableCctv", config.EnableCctv);
                config.EnableAlpr = settings.GetValue("Surveillance", "EnableAlpr", config.EnableAlpr);
                config.CctvScanRadius = ClampFloat(settings.GetValue("Surveillance", "CctvScanRadius", config.CctvScanRadius), 10.0f, 80.0f);
                config.TrafficCamScanRadius = ClampFloat(settings.GetValue("Surveillance", "TrafficCamScanRadius", config.TrafficCamScanRadius), 10.0f, 100.0f);
                config.AlprCruiserScanRadius = ClampFloat(settings.GetValue("Surveillance", "AlprCruiserScanRadius", config.AlprCruiserScanRadius), 10.0f, 80.0f);
                config.CctvScanDurationSeconds = ClampFloat(settings.GetValue("Surveillance", "CctvScanDurationSeconds", config.CctvScanDurationSeconds), 0.5f, 8.0f);

                // [Identity]
                config.UnmaskedWitnessIdChance = ClampFloat(settings.GetValue("Identity", "UnmaskedWitnessIdChance", config.UnmaskedWitnessIdChance), 0.0f, 1.0f);
                config.MaskedWitnessIdChance = ClampFloat(settings.GetValue("Identity", "MaskedWitnessIdChance", config.MaskedWitnessIdChance), 0.0f, 1.0f);
                config.CctvUnmaskedIdChance = ClampFloat(settings.GetValue("Identity", "CctvUnmaskedIdChance", config.CctvUnmaskedIdChance), 0.0f, 1.0f);
                config.CctvMaskedIdChance = ClampFloat(settings.GetValue("Identity", "CctvMaskedIdChance", config.CctvMaskedIdChance), 0.0f, 1.0f);
                config.CrimeSceneForensicIdChance = ClampFloat(settings.GetValue("Identity", "CrimeSceneForensicIdChance", config.CrimeSceneForensicIdChance), 0.0f, 1.0f);
                config.AlprIdChance = ClampFloat(settings.GetValue("Identity", "AlprIdChance", config.AlprIdChance), 0.0f, 1.0f);
                config.DisguisedCopSpotMultiplier = ClampFloat(settings.GetValue("Identity", "DisguisedCopSpotMultiplier", config.DisguisedCopSpotMultiplier), 0.1f, 1.0f);

                // [HUD]
                config.ShowWorldIcon = settings.GetValue("HUD", "ShowWorldIcon", config.ShowWorldIcon);
                config.ShowWitnessBlip = settings.GetValue("HUD", "ShowWitnessBlip", config.ShowWitnessBlip);
                config.ShowSearchZoneBlip = settings.GetValue("HUD", "ShowSearchZoneBlip", config.ShowSearchZoneBlip);
                config.UseCustomWantedStars = settings.GetValue("HUD", "UseCustomWantedStars", config.UseCustomWantedStars);
                config.WantedStarScale = ClampFloat(settings.GetValue("HUD", "WantedStarScale", config.WantedStarScale), 0.03f, 0.14f);
                config.ShowEvidenceTraceList = settings.GetValue("HUD", "ShowEvidenceTraceList", config.ShowEvidenceTraceList);
                config.TraceListTextScale = ClampFloat(settings.GetValue("HUD", "TraceListTextScale", config.TraceListTextScale), 0.25f, 0.85f);
                config.ShowHeatZoneBlip = settings.GetValue("HUD", "ShowHeatZoneBlip", config.ShowHeatZoneBlip);
                config.ShowCctvScanIndicator = settings.GetValue("HUD", "ShowCctvScanIndicator", config.ShowCctvScanIndicator);
            }
            catch
            {
                return new ModConfig();
            }

            return config;
        }

        private static string ResolveIniPath(string scriptFilename)
        {
            if (!string.IsNullOrWhiteSpace(scriptFilename))
            {
                string nextToScript = Path.ChangeExtension(scriptFilename, ".ini");
                if (File.Exists(nextToScript))
                {
                    return nextToScript;
                }
            }

            string fallback = Path.Combine("scripts", "GTAVI_DynamicDispatch.ini");
            return File.Exists(fallback) ? fallback : null;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static float ClampFloat(float value, float min, float max)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
