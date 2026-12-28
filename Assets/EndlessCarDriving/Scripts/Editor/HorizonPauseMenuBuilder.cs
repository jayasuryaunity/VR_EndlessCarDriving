using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Oculus.Interaction;
using Oculus.Interaction.Surfaces;
using EndlessCarDriving.Core;
using EndlessCarDriving.UI;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Generates crisp Pause UI frosted-glass sprites matching the Retry Menu design language
    /// and builds/wires the 3D curved PanoramicPauseMenu inside the Lexus cockpit.
    /// </summary>
    public static class HorizonPauseMenuBuilder
    {
        private const string SpritesRoot = "Assets/EndlessCarDriving/UI/Sprites/";
        private const string RtRoot = "Assets/EndlessCarDriving/UI/RenderTextures/";
        private const string MatRoot = "Assets/EndlessCarDriving/Materials/";
        private const string FontPath = "Assets/EndlessCarDriving/UI/Fonts/ARIALNB SDF.asset";

        [MenuItem("EndlessCarDriving/Build Panoramic Pause Menu")]
        public static void BuildPanoramicPauseMenu()
        {
            var uiRoot = Object.FindAnyObjectByType<HorizonSpatialStartUI>(FindObjectsInactive.Include);
            if (uiRoot == null)
            {
                Debug.LogError("HorizonSpatialStartUI not found in active scene!");
                return;
            }

            var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(FontPath);
            if (font == null)
            {
                Debug.LogError("Missing TMP_FontAsset at " + FontPath);
                return;
            }

            // Generate crisp Pause sprites cleanly on first build or refresh
            GeneratePauseSprites();

            var rtLeft = EnsureRT(RtRoot + "RT_PauseLeftWing.renderTexture", 1200, 1240);
            var rtRight = EnsureRT(RtRoot + "RT_PauseRightWing.renderTexture", 1200, 1240);
            var rtCenter = EnsureRT(RtRoot + "RT_PauseCenter.renderTexture", 1760, 1240);

            Shader curvedShader = Shader.Find("EndlessCarDriving/URPCurvedSpatialUI");
            var matLeft = EnsureCurvedMat(MatRoot + "Mat_Curved_PauseLeftWing.mat", curvedShader, rtLeft,
                new Color(0.030f, 0.110f, 0.190f, 0.40f), new Color(0.54f, 0.94f, 1.0f, 0.78f), 1.0f, 1.5f);
            var matRight = EnsureCurvedMat(MatRoot + "Mat_Curved_PauseRightWing.mat", curvedShader, rtRight,
                new Color(0.031f, 0.110f, 0.188f, 0.40f), new Color(0.541f, 0.941f, 1.0f, 0.78f), -1.0f, 1.5f);
            var matCenter = EnsureCurvedMat(MatRoot + "Mat_Curved_PauseCenter.mat", curvedShader, rtCenter,
                Color.clear, Color.clear, 0.0f, 1.0f);

            Transform parentTransform = uiRoot.transform;
            var existing = parentTransform.Find("PanoramicPauseMenu");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            var pauseRoot = new GameObject("PanoramicPauseMenu");
            pauseRoot.transform.SetParent(parentTransform, false);
            pauseRoot.transform.localPosition = Vector3.zero;
            pauseRoot.transform.localRotation = Quaternion.identity;
            pauseRoot.transform.localScale = Vector3.one;

            var pauseController = pauseRoot.AddComponent<HorizonSpatialPauseUI>();

            var anchor = new GameObject("PausePanoramicAnchor");
            anchor.layer = 5;
            anchor.transform.SetParent(pauseRoot.transform, false);
            anchor.transform.localPosition = new Vector3(-0.46f, 1.38f, -0.30f);
            anchor.transform.localRotation = Quaternion.identity;

            var stage = new GameObject("OffscreenPauseUIStage");
            stage.transform.SetParent(pauseRoot.transform, false);
            stage.transform.localPosition = new Vector3(0f, -180f, 0f);

            Transform vrRayOrigin = GameObject.Find("RightControllerAnchor")?.transform;

            var (leftCam, leftCanvas, leftGr) = CreateOffscreenStage(stage.transform, "PauseLeftWing", new Vector3(0f, 0f, 0f), 1200, 1240, rtLeft);
            var (rightCam, rightCanvas, rightGr) = CreateOffscreenStage(stage.transform, "PauseRightWing", new Vector3(3f, 0f, 0f), 1200, 1240, rtRight);
            var (centerCam, centerCanvas, centerGr) = CreateOffscreenStage(stage.transform, "PauseCenter", new Vector3(6f, 0f, 0f), 1760, 1240, rtCenter);

            var leftMesh = CreateCurvedPanel(anchor.transform, "PauseLeftWing_CurvedMesh",
                new Vector3(-0.375f, 0.025f, 0.445f), Quaternion.Euler(0f, 320.5f, 0f), 1.32f,
                0.42f, 38f, 0.270f, matLeft, leftCam, leftCanvas, leftGr, rtLeft, vrRayOrigin, interactive: false);

            var rightMesh = CreateCurvedPanel(anchor.transform, "PauseRightWing_CurvedMesh",
                new Vector3(0.375f, 0.025f, 0.445f), Quaternion.Euler(0f, 39.5f, 0f), 1.32f,
                0.42f, 38f, 0.270f, matRight, rightCam, rightCanvas, rightGr, rtRight, vrRayOrigin, interactive: true);

            var centerMesh = CreateCurvedPanel(anchor.transform, "PauseCenter_CurvedMesh",
                new Vector3(0.0f, 0.088f, 0.545f), Quaternion.identity, 2.08f,
                0.36f, 44f, 0.168f, matCenter, centerCam, centerCanvas, centerGr, rtCenter, vrRayOrigin, interactive: true);

            // Load sprites cleanly
            var divSprite = LoadSprite("UI_DividerLine_Feathered.png");
            var cyanDot = LoadSprite("UI_CyanDot.png");
            var bannerPause = LoadSprite("UI_Banner_PauseCyan.png");
            var pauseBadgeIcon = LoadSprite("Icon_PauseCircleCyan.png");
            var resumeBtn = LoadSprite("UI_Btn_PauseResume.png");
            var resumeBtnHover = LoadSprite("UI_Btn_PauseResume_Hover.png");
            var darkBtn = LoadSprite("UI_Btn_PauseDarkSlant.png");
            var darkBtnHover = LoadSprite("UI_Btn_PauseDarkSlant_Hover.png");
            var quitBtn = LoadSprite("UI_Btn_QuitCrimsonPill.png");
            var quitBtnHover = LoadSprite("UI_Btn_QuitCrimsonPill_Hover.png");
            var playIco = LoadSprite("Icon_Play.png");
            var retryIco = LoadSprite("Icon_RetryWhite.png");
            var settingsIco = LoadSprite("Icon_PauseGearWhite.png");
            var exitIco = LoadSprite("Icon_ExitDoorWhite.png");
            var trackBg = LoadSprite("UI_ProgressTrack_Dark.png");
            var fillCyan = LoadSprite("UI_ProgressFill_Cyan.png");
            var carIcon = LoadSprite("Icon_CarSmallWhite.png");
            var roadIcon = LoadSprite("Icon_TrackRoadWhite.png");
            var trafficIcon = LoadSprite("Icon_TrafficCarsWhite.png");

            // 1. LEFT WING: CURRENT RUN STATS
            var leftT = leftCanvas.transform;
            CreateTMP(leftT, "RunStatsHeader", "CURRENT RUN STATS", font, 50f, FontStyles.Bold,
                new Color(0.96f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-110f, 485f), new Vector2(740f, 70f));
            CreateImage(leftT, "HeaderDiv", divSprite, new Color(1f, 1f, 1f, 0.92f), new Vector2(-60f, 430f), new Vector2(840f, 14f));

            CreateTMP(leftT, "ScoreLbl", "SCORE:", font, 31f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, 366f), new Vector2(540f, 44f));
            var scoreVal = CreateTMP(leftT, "ScoreVal", "0 pts", font, 56f, FontStyles.Bold,
                new Color(0.98f, 0.78f, 0.30f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, 304f), new Vector2(670f, 68f));

            CreateImage(leftT, "Div_1", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, 238f), new Vector2(840f, 8f));

            CreateTMP(leftT, "DistLbl", "DISTANCE:", font, 30f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-315f, 182f), new Vector2(330f, 44f));
            var distVal = CreateTMP(leftT, "DistVal", "0.0 KM", font, 52f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-315f, 120f), new Vector2(330f, 66f));

            CreateTMP(leftT, "TimeLbl", "TIME ELAPSED:", font, 28f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineRight, new Vector2(140f, 182f), new Vector2(360f, 44f));
            var timeVal = CreateTMP(leftT, "TimeElapsedVal", "00:00", font, 52f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineRight, new Vector2(140f, 120f), new Vector2(360f, 66f));

            CreateImage(leftT, "Div_2", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, 55f), new Vector2(840f, 8f));

            CreateTMP(leftT, "SpeedLbl", "CURRENT SPEED:", font, 30f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, -2f), new Vector2(540f, 44f));
            var speedVal = CreateTMP(leftT, "CurrentSpeedVal", "0 KM/H", font, 54f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, -64f), new Vector2(670f, 68f));

            CreateImage(leftT, "Div_3", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, -130f), new Vector2(840f, 8f));

            CreateTMP(leftT, "GearLbl", "GEAR:", font, 30f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, -186f), new Vector2(540f, 44f));
            var gearVal = CreateTMP(leftT, "GearVal", "D1 (DRIVE AUTO 1ST)", font, 43f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-110f, -246f), new Vector2(740f, 62f));

            CreateImage(leftT, "Div_4", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, -310f), new Vector2(840f, 8f));

            CreateTMP(leftT, "BestRunLbl", "BEST RUN:", font, 30f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, -366f), new Vector2(540f, 44f));
            var bestRunVal = CreateTMP(leftT, "BestRunVal", "0.0 KM", font, 52f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, -426f), new Vector2(670f, 66f));

            // 2. RIGHT WING: ACTIVE OBJECTIVES + INLINE QUICK SETTINGS
            var rightT = rightCanvas.transform;
            CreateTMP(rightT, "ActiveObjectivesHeader", "ACTIVE OBJECTIVES", font, 50f, FontStyles.Bold,
                new Color(0.96f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(65f, 485f), new Vector2(720f, 70f));
            CreateImage(rightT, "HeaderDiv", divSprite, new Color(1f, 1f, 1f, 0.92f), new Vector2(75f, 430f), new Vector2(840f, 14f));

            // Objectives container
            var objGroup = new GameObject("ObjectivesGroup", typeof(RectTransform));
            objGroup.layer = 5;
            var objRt = objGroup.GetComponent<RectTransform>();
            objRt.SetParent(rightT, false);
            objRt.anchoredPosition = Vector2.zero;
            objRt.sizeDelta = new Vector2(1200f, 1240f);

            CreateTMP(objRt, "QuestsHdr", "DAILY QUESTS & SETTINGS", font, 31f, FontStyles.Bold,
                new Color(0.70f, 0.82f, 0.92f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(40f, 368f), new Vector2(680f, 46f));

            // Quest 1
            var q1Dot = CreateImage(objRt, "Q1Dot", cyanDot, Color.white, new Vector2(-285f, 298f), new Vector2(28f, 28f));
            CreateTMP(objRt, "Q1Title", "Overtake 15 Cars", font, 35f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(125f, 298f), new Vector2(760f, 48f));
            var q1Status = CreateTMP(objRt, "Q1Status", "[0/15]", font, 29f, FontStyles.Bold,
                new Color(0.76f, 0.90f, 0.98f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(130f, 246f), new Vector2(760f, 42f));

            var (q1Row, q1Fill, q1Pct) = CreateQuestProgressRow(objRt, "Q1ProgressRow", new Vector2(150f, 246f), 270f, trackBg, fillCyan, font);

            // Quest 2
            var q2Dot = CreateImage(objRt, "Q2Dot", cyanDot, Color.white, new Vector2(-285f, 168f), new Vector2(28f, 28f));
            CreateTMP(objRt, "Q2Title", "Drive 5,000m", font, 35f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(125f, 168f), new Vector2(760f, 48f));
            var q2Status = CreateTMP(objRt, "Q2Status", "[0m / 5,000m]", font, 28f, FontStyles.Bold,
                new Color(0.76f, 0.90f, 0.98f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(130f, 116f), new Vector2(760f, 42f));

            var (q2Row, q2Fill, q2Pct) = CreateQuestProgressRow(objRt, "Q2ProgressRow", new Vector2(150f, 116f), 205f, trackBg, fillCyan, font);

            CreateImage(objRt, "Div_R1", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(75f, 52f), new Vector2(840f, 8f));

            // Vehicle / Track / Traffic Live Readouts with crisp vector icons
            CreateImage(objRt, "VehicleIcon", carIcon, new Color(0.86f, 0.94f, 1f, 0.98f), new Vector2(-265f, -14f), new Vector2(48f, 48f));
            CreateTMP(objRt, "VehicleLbl", "VEHICLE:", font, 28f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(85f, -14f), new Vector2(600f, 40f));
            var vehicleVal = CreateTMP(objRt, "VehicleVal", "Lexus LC 500 Wald • Sport S+", font, 33f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(115f, -64f), new Vector2(720f, 46f));

            CreateImage(objRt, "TrackIcon", roadIcon, new Color(0.86f, 0.94f, 1f, 0.98f), new Vector2(-265f, -152f), new Vector2(48f, 48f));
            CreateTMP(objRt, "TrackLbl", "TRACK:", font, 28f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(85f, -152f), new Vector2(600f, 40f));
            var trackVal = CreateTMP(objRt, "TrackVal", "Golden Highway (Endless)", font, 33f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(115f, -202f), new Vector2(720f, 46f));

            CreateImage(objRt, "TrafficIcon", trafficIcon, new Color(0.86f, 0.94f, 1f, 0.98f), new Vector2(-265f, -290f), new Vector2(48f, 48f));
            CreateTMP(objRt, "TrafficLbl", "TRAFFIC:", font, 28f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(85f, -290f), new Vector2(600f, 40f));
            var trafficVal = CreateTMP(objRt, "TrafficVal", "Highway Flow (1.0x)", font, 33f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(115f, -340f), new Vector2(720f, 46f));

            // Inline Quick Settings Group (toggled on/off by SETTINGS & OPTIONS)
            var setGroup = new GameObject("QuickSettingsGroup", typeof(RectTransform));
            setGroup.layer = 5;
            var setRt = setGroup.GetComponent<RectTransform>();
            setRt.SetParent(rightT, false);
            setRt.anchoredPosition = Vector2.zero;
            setRt.sizeDelta = new Vector2(1200f, 1240f);

            CreateTMP(setRt, "SettingsSubHdr", "QUICK SETTINGS", font, 34f, FontStyles.Bold,
                new Color(0.58f, 0.90f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(65f, 360f), new Vector2(700f, 48f));

            var (setTimeBtn, setTimeVal) = CreateSettingCycleRow(setRt, "SettingTimeRow", "TIME OF DAY", "Golden Highway", new Vector2(60f, 225f), darkBtn, darkBtnHover, font);
            var (setTrafBtn, setTrafVal) = CreateSettingCycleRow(setRt, "SettingTrafficRow", "TRAFFIC DENSITY", "Highway Flow (1.0x)", new Vector2(60f, 45f), darkBtn, darkBtnHover, font);
            var (setTuneBtn, setTuneVal) = CreateSettingCycleRow(setRt, "SettingTuneRow", "VEHICLE TUNE", "Sport S+", new Vector2(60f, -135f), darkBtn, darkBtnHover, font);

            var backBtnObj = CreateButtonWithGlow(setRt, "BackToObjectivesButton", resumeBtn, resumeBtnHover,
                new Vector2(60f, -340f), new Vector2(700f, 154f), 0.20f, out var backBtn);
            CreateTMP(backBtnObj.transform, "Label", "BACK TO OBJECTIVES", font, 34f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.Center, Vector2.zero, new Vector2(560f, 70f));

            setGroup.SetActive(false);

            // 3. CENTER CANVAS: GAME PAUSED Banner + Retry-Style Uniform Glass Buttons + Quick Resume Hint
            var cenT = centerCanvas.transform;
            var bannerImg = CreateImage(cenT, "GamePausedBanner", bannerPause, Color.white, new Vector2(0f, 456f), new Vector2(1740f, 268f));
            CreateImage(bannerImg.transform, "PauseCircleIcon", pauseBadgeIcon, Color.white, new Vector2(-430f, 4f), new Vector2(130f, 130f));
            CreateTMP(bannerImg.transform, "BannerTitleShadow", "GAME PAUSED", font, 68f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.48f), TextAlignmentOptions.MidlineLeft, new Vector2(152f, 30f), new Vector2(980f, 86f));
            CreateTMP(bannerImg.transform, "BannerTitle", "GAME PAUSED", font, 68f, FontStyles.Bold,
                new Color(0.98f, 0.99f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(150f, 32f), new Vector2(980f, 86f));
            CreateTMP(bannerImg.transform, "BannerSubShadow", "HORIZON DRIVE VR: INFINITE ROADS", font, 31f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.48f), TextAlignmentOptions.MidlineLeft, new Vector2(152f, -34f), new Vector2(980f, 50f));
            CreateTMP(bannerImg.transform, "BannerSub", "HORIZON DRIVE VR: INFINITE ROADS", font, 31f, FontStyles.Bold,
                new Color(0.84f, 0.95f, 1f, 0.98f), TextAlignmentOptions.MidlineLeft, new Vector2(150f, -32f), new Vector2(980f, 50f));

            // 1) RESUME (Hero luminous cyan/gold slanted glass matching Retry Menu style)
            var resumeBtnObj = CreateButtonWithGlow(cenT, "ResumeButton", resumeBtn, resumeBtnHover,
                new Vector2(0f, 186f), new Vector2(990f, 216f), 0.35f, out var resBtn);
            CreateImage(resumeBtnObj.transform, "Icon", playIco, Color.white, new Vector2(-150f, 0f), new Vector2(62f, 62f));
            CreateTMP(resumeBtnObj.transform, "LabelShadow", "RESUME", font, 58f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.58f), TextAlignmentOptions.MidlineLeft, new Vector2(74f, -2f), new Vector2(360f, 92f));
            CreateTMP(resumeBtnObj.transform, "Label", "RESUME", font, 58f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(72f, 0f), new Vector2(360f, 92f));

            // 2) RESTART RUN (Uniform secondary size 900x186 matching Retry Menu craft)
            var restartBtnObj = CreateButtonWithGlow(cenT, "RestartRunButton", darkBtn, darkBtnHover,
                new Vector2(0f, 2f), new Vector2(900f, 186f), 0.0f, out var rstBtn);
            CreateImage(restartBtnObj.transform, "Icon", retryIco, Color.white, new Vector2(-175f, 0f), new Vector2(56f, 56f));
            CreateTMP(restartBtnObj.transform, "LabelShadow", "RESTART RUN", font, 43f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.65f), TextAlignmentOptions.MidlineLeft, new Vector2(70f, -2f), new Vector2(410f, 76f));
            CreateTMP(restartBtnObj.transform, "Label", "RESTART RUN", font, 43f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(68f, 0f), new Vector2(410f, 76f));

            // 3) SETTINGS & OPTIONS (Uniform secondary size 900x186)
            var settingsBtnObj = CreateButtonWithGlow(cenT, "SettingsOptionsButton", darkBtn, darkBtnHover,
                new Vector2(0f, -162f), new Vector2(900f, 186f), 0.0f, out var optBtn);
            CreateImage(settingsBtnObj.transform, "Icon", settingsIco, Color.white, new Vector2(-235f, 0f), new Vector2(54f, 54f));
            CreateTMP(settingsBtnObj.transform, "LabelShadow", "SETTINGS & OPTIONS", font, 41f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.65f), TextAlignmentOptions.MidlineLeft, new Vector2(68f, -2f), new Vector2(530f, 76f));
            CreateTMP(settingsBtnObj.transform, "Label", "SETTINGS & OPTIONS", font, 41f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(66f, 0f), new Vector2(530f, 76f));

            // 4) QUIT TO MENU (Uniform secondary size 900x186 using Retry Menu's exact UI_Btn_QuitCrimsonPill)
            var quitBtnObj = CreateButtonWithGlow(cenT, "QuitToMenuButton", quitBtn, quitBtnHover,
                new Vector2(0f, -326f), new Vector2(900f, 186f), 0.0f, out var qBtn);
            CreateImage(quitBtnObj.transform, "Icon", exitIco, Color.white, new Vector2(-180f, 0f), new Vector2(56f, 56f));
            CreateTMP(quitBtnObj.transform, "LabelShadow", "QUIT TO MENU", font, 43f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.68f), TextAlignmentOptions.MidlineLeft, new Vector2(70f, -2f), new Vector2(410f, 76f));
            CreateTMP(quitBtnObj.transform, "Label", "QUIT TO MENU", font, 43f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(68f, 0f), new Vector2(410f, 76f));

            // Hint below Quit button cleanly above steering wheel top rim
            CreateTMP(cenT, "QuickResumeHintShadow", "Press [X] or Trigger to Resume", font, 33f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.78f), TextAlignmentOptions.Center, new Vector2(2f, -455f), new Vector2(1140f, 58f));
            CreateTMP(cenT, "QuickResumeHint", "Press <color=#F7D560>[X]</color> or <color=#FFFFFF>Trigger</color> to Resume", font, 33f, FontStyles.Bold,
                new Color(0.90f, 0.95f, 1f, 0.97f), TextAlignmentOptions.Center, new Vector2(0f, -453f), new Vector2(1140f, 58f));

            // 4. Serialize references onto HorizonSpatialPauseUI
            var pso = new SerializedObject(pauseController);
            pso.FindProperty("pauseScoreText").objectReferenceValue = scoreVal;
            pso.FindProperty("pauseDistanceText").objectReferenceValue = distVal;
            pso.FindProperty("pauseTimeElapsedText").objectReferenceValue = timeVal;
            pso.FindProperty("pauseCurrentSpeedText").objectReferenceValue = speedVal;
            pso.FindProperty("pauseGearText").objectReferenceValue = gearVal;
            pso.FindProperty("pauseBestRunText").objectReferenceValue = bestRunVal;

            pso.FindProperty("objectivesGroupRoot").objectReferenceValue = objGroup;
            pso.FindProperty("quest1StatusText").objectReferenceValue = q1Status;
            pso.FindProperty("quest1ProgressRow").objectReferenceValue = q1Row;
            pso.FindProperty("quest1ProgressFill").objectReferenceValue = q1Fill;
            pso.FindProperty("quest1PercentText").objectReferenceValue = q1Pct;
            pso.FindProperty("quest1DotImage").objectReferenceValue = q1Dot;

            pso.FindProperty("quest2StatusText").objectReferenceValue = q2Status;
            pso.FindProperty("quest2ProgressRow").objectReferenceValue = q2Row;
            pso.FindProperty("quest2ProgressFill").objectReferenceValue = q2Fill;
            pso.FindProperty("quest2PercentText").objectReferenceValue = q2Pct;
            pso.FindProperty("quest2DotImage").objectReferenceValue = q2Dot;

            pso.FindProperty("vehicleValueText").objectReferenceValue = vehicleVal;
            pso.FindProperty("trackValueText").objectReferenceValue = trackVal;
            pso.FindProperty("trafficValueText").objectReferenceValue = trafficVal;

            pso.FindProperty("quickSettingsGroupRoot").objectReferenceValue = setGroup;
            pso.FindProperty("settingsTimeOfDayButton").objectReferenceValue = setTimeBtn;
            pso.FindProperty("settingsTimeOfDayValueText").objectReferenceValue = setTimeVal;
            pso.FindProperty("settingsTrafficButton").objectReferenceValue = setTrafBtn;
            pso.FindProperty("settingsTrafficValueText").objectReferenceValue = setTrafVal;
            pso.FindProperty("settingsTuneButton").objectReferenceValue = setTuneBtn;
            pso.FindProperty("settingsTuneValueText").objectReferenceValue = setTuneVal;
            pso.FindProperty("settingsBackButton").objectReferenceValue = backBtn;

            pso.FindProperty("resumeButton").objectReferenceValue = resBtn;
            pso.FindProperty("restartRunButton").objectReferenceValue = rstBtn;
            pso.FindProperty("settingsOptionsButton").objectReferenceValue = optBtn;
            pso.FindProperty("quitToMenuButton").objectReferenceValue = qBtn;

            var bridgesProp = pso.FindProperty("curvedBridges");
            bridgesProp.arraySize = 3;
            bridgesProp.GetArrayElementAtIndex(0).objectReferenceValue = leftMesh.GetComponent<CurvedUIBridge>();
            bridgesProp.GetArrayElementAtIndex(1).objectReferenceValue = rightMesh.GetComponent<CurvedUIBridge>();
            bridgesProp.GetArrayElementAtIndex(2).objectReferenceValue = centerMesh.GetComponent<CurvedUIBridge>();
            pso.ApplyModifiedProperties();
            EditorUtility.SetDirty(pauseController);

            // Wire HorizonSpatialStartUI.panoramicPauseUI
            var startSo = new SerializedObject(uiRoot);
            startSo.FindProperty("panoramicPauseUI").objectReferenceValue = pauseController;
            startSo.ApplyModifiedProperties();
            EditorUtility.SetDirty(uiRoot);

            Canvas.ForceUpdateCanvases();
            leftMesh.GetComponent<CurvedUIBridge>().RenderNow();
            rightMesh.GetComponent<CurvedUIBridge>().RenderNow();
            centerMesh.GetComponent<CurvedUIBridge>().RenderNow();
            pauseRoot.SetActive(false);

            AssetDatabase.SaveAssets();
            Debug.Log("Built & wired PanoramicPauseMenu cleanly!");
        }

        private static (GameObject row, Image fillImg, TMP_Text pctTxt) CreateQuestProgressRow(
            Transform parent, string name, Vector2 pos, float trackWidth, Sprite trackSprite, Sprite fillSprite, TMP_FontAsset font)
        {
            var rowGo = new GameObject(name, typeof(RectTransform));
            rowGo.layer = 5;
            var rowRt = rowGo.GetComponent<RectTransform>();
            rowRt.SetParent(parent, false);
            rowRt.anchoredPosition = pos;
            rowRt.sizeDelta = new Vector2(460f, 36f);

            float rightEnd = 105f;
            float trackCenterX = rightEnd - trackWidth * 0.5f;
            var trackImg = CreateImage(rowRt, "Track", trackSprite, Color.white, new Vector2(trackCenterX, 0f), new Vector2(trackWidth, 38f));
            trackImg.type = Image.Type.Sliced;

            var fillImg = CreateImage(trackImg.transform, "Fill", fillSprite, Color.white, Vector2.zero, new Vector2(trackWidth - 10f, 28f));
            fillImg.type = Image.Type.Filled;
            fillImg.fillMethod = Image.FillMethod.Horizontal;
            fillImg.fillOrigin = (int)Image.OriginHorizontal.Left;
            fillImg.fillAmount = 0f;

            var pctTxt = CreateTMP(rowRt, "Pct", "0%", font, 28f, FontStyles.Bold,
                new Color(0.95f, 0.80f, 0.44f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(rightEnd + 58f, 0f), new Vector2(100f, 38f));

            return (rowGo, fillImg, pctTxt);
        }

        private static (Button btn, TMP_Text valTxt) CreateSettingCycleRow(
            Transform parent, string name, string title, string initialVal, Vector2 pos, Sprite bg, Sprite hover, TMP_FontAsset font)
        {
            var btnObj = CreateButtonWithGlow(parent, name, bg, hover, pos, new Vector2(780f, 178f), 0f, out var btn);
            CreateTMP(btnObj.transform, "Lbl", title, font, 24f, FontStyles.Bold,
                new Color(0.62f, 0.80f, 0.94f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-12f, 24f), new Vector2(540f, 36f));
            var valTxt = CreateTMP(btnObj.transform, "Val", initialVal, font, 34f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(-12f, -20f), new Vector2(540f, 44f));
            return (btn, valTxt);
        }

        private static float HermiteStep(float edge0, float edge1, float x)
        {
            float denom = Mathf.Abs(edge1 - edge0) > 1e-6f ? (edge1 - edge0) : 1e-6f;
            float t = Mathf.Clamp01((x - edge0) / denom);
            return t * t * (3f - 2f * t);
        }

        private static float MicroNoise(int x, int y)
        {
            uint n = (uint)(x * 374761393 + y * 668265263);
            n = (n ^ (n >> 13)) * 1274126177u;
            return ((n ^ (n >> 16)) & 0xFFFFu) / 65535f;
        }

        private static void GeneratePauseSprites()
        {
            CreateSlantedBannerTexture(SpritesRoot + "UI_Banner_PauseCyan.png", 1740, 268);

            // Match Retry Menu UI_Btn_StartRunGold dimensions (1200x340, padX=100, padY=46 -> zero edge clipping!)
            CreateRetryStylePillTexture(SpritesRoot + "UI_Btn_PauseResume.png", 1200, 340, 100f, 46f,
                new Color(0.06f, 0.30f, 0.44f, 0.72f), new Color(0.14f, 0.52f, 0.70f, 0.76f),
                new Color(0.99f, 0.80f, 0.36f, 1.0f), new Color(0.38f, 0.92f, 1.0f, 1.0f),
                new Color(0.84f, 0.98f, 1.0f, 0.92f), isHoverOverlayOnly: false, isHeroGoldCyan: true);
            CreateRetryStylePillTexture(SpritesRoot + "UI_Btn_PauseResume_Hover.png", 1200, 340, 100f, 46f,
                Color.clear, Color.clear,
                new Color(1.00f, 0.84f, 0.42f, 1.0f), new Color(0.55f, 0.96f, 1.0f, 1.0f),
                new Color(0.95f, 1.0f, 1.0f, 1.0f), isHoverOverlayOnly: true, isHeroGoldCyan: true);

            // Match Retry Menu UI_Btn_QuitCrimsonPill dimensions (1180x310, padX=104, padY=48 -> exact sibling fit!)
            CreateRetryStylePillTexture(SpritesRoot + "UI_Btn_PauseDarkSlant.png", 1180, 310, 104f, 48f,
                new Color(0.045f, 0.115f, 0.195f, 0.68f), new Color(0.085f, 0.215f, 0.340f, 0.72f),
                new Color(0.36f, 0.84f, 0.98f, 0.96f), new Color(0.48f, 0.92f, 1.0f, 0.98f),
                new Color(0.76f, 0.96f, 1.0f, 0.88f), isHoverOverlayOnly: false, isHeroGoldCyan: false);
            CreateRetryStylePillTexture(SpritesRoot + "UI_Btn_PauseDarkSlant_Hover.png", 1180, 310, 104f, 48f,
                Color.clear, Color.clear,
                new Color(0.54f, 0.92f, 1.0f, 1.0f), new Color(0.68f, 0.96f, 1.0f, 1.0f),
                new Color(0.92f, 0.99f, 1.0f, 1.0f), isHoverOverlayOnly: true, isHeroGoldCyan: false);

            CreatePauseBadgeTexture(SpritesRoot + "Icon_PauseCircleCyan.png", 144);
            CreateRoundedTrackTexture(SpritesRoot + "UI_ProgressTrack_Dark.png", 560, 60, isFill: false);
            CreateRoundedTrackTexture(SpritesRoot + "UI_ProgressFill_Cyan.png", 548, 44, isFill: true);
            CreateSimpleCarIcon(SpritesRoot + "Icon_CarSmallWhite.png", 144);
            CreateSimpleRoadIcon(SpritesRoot + "Icon_TrackRoadWhite.png", 144);
            CreateSimpleTrafficIcon(SpritesRoot + "Icon_TrafficCarsWhite.png", 144);
            CreatePauseGearIcon(SpritesRoot + "Icon_PauseGearWhite.png", 84);
            AssetDatabase.Refresh();
        }

        private static void SavePngAsSprite(string assetPath, Texture2D tex, Vector4? spriteBorder = null)
        {
            string dir = Path.GetDirectoryName(assetPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            if (AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
                AssetDatabase.DeleteAsset(assetPath);

            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            if (AssetImporter.GetAtPath(assetPath) is TextureImporter ti)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.wrapMode = TextureWrapMode.Clamp;
                if (spriteBorder.HasValue)
                    ti.spriteBorder = spriteBorder.Value;
                ti.SaveAndReimport();
            }
        }

        private static void CreateSlantedBannerTexture(string path, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var cols = new Color[w * h];
            float hw = w * 0.5f, hh = h * 0.5f;

            for (int y = 0; y < h; y++)
            {
                float ny = (y - hh) / hh; // -1 (bottom) .. +1 (top)
                // Taper inward slightly at bottom (\___________/) matching reference windshield banner
                float widthFactor = Mathf.Lerp(0.91f, 1.00f, ny * 0.5f + 0.5f);
                float edgeV = 1f - Mathf.Abs(ny);
                float innerYMask = HermiteStep(0.03f, 0.14f, edgeV);

                // Glowing horizontal cyan rails along top & bottom edges
                float barDist = Mathf.Abs(Mathf.Abs(ny) - 0.87f);
                float barCore = Mathf.Exp(-(barDist * barDist) * 1450f);
                float barHalo = Mathf.Exp(-(barDist * barDist) * 120f) * 0.55f;

                for (int x = 0; x < w; x++)
                {
                    float nx = (x - hw) / (hw * widthFactor); // -1..+1
                    float edgeH = 1f - Mathf.Abs(nx);
                    float featherX = HermiteStep(0.00f, 0.20f, edgeH);
                    float rimFeatherX = HermiteStep(0.02f, 0.18f, edgeH);

                    float grain = (MicroNoise(x, y) - 0.5f) * 0.022f;
                    float sheen = Mathf.Clamp01(0.45f - (nx * 0.22f + (1f - (ny * 0.5f + 0.5f)) * 0.55f)) * 0.09f;
                    float vertGrad = ny * 0.5f + 0.5f;

                    Color glassBase = Color.Lerp(
                        new Color(0.030f, 0.110f, 0.195f, 0.54f),
                        new Color(0.065f, 0.215f, 0.345f, 0.58f),
                        vertGrad);
                    glassBase.r = Mathf.Clamp01(glassBase.r + grain + sheen);
                    glassBase.g = Mathf.Clamp01(glassBase.g + grain + sheen * 1.25f);
                    glassBase.b = Mathf.Clamp01(glassBase.b + grain + sheen * 1.45f);
                    float glassA = glassBase.a * featherX * innerYMask;

                    // Subtle inner cyan mist + crisp laser rails
                    float edgeWash = Mathf.Exp(-Mathf.Max(0f, 0.87f - Mathf.Abs(ny)) * 4.5f) * 0.18f * innerYMask * featherX;
                    Color rimCol = Color.Lerp(new Color(0.32f, 0.90f, 1.0f, 1f), new Color(0.88f, 0.99f, 1.0f, 1f), barCore);

                    float railStrength = Mathf.Sqrt(Mathf.Clamp01((barCore + barHalo * 1.10f) * rimFeatherX));
                    Color finalCol = Color.Lerp(glassBase, rimCol, Mathf.Clamp01(railStrength * 0.94f + edgeWash));
                    finalCol.a = Mathf.Clamp01(Mathf.Max(glassA, railStrength));
                    cols[y * w + x] = finalCol;
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static void CreateRetryStylePillTexture(
            string path, int w, int h, float padX, float padY,
            Color fillDark, Color fillLight,
            Color topLeftGlowCol, Color botRightGlowCol, Color innerHairlineCol,
            bool isHoverOverlayOnly, bool isHeroGoldCyan)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var cols = new Color[w * h];
            float rx = w * 0.5f - padX;
            float ry = h * 0.5f - padY;
            float rad = 22f;
            float maxGlowDist = Mathf.Max(10f, padY - 8f); // guarantees 8px+ zero-alpha border!
            float maxSlantPx = 30f; // matching Retry Menu UI_Btn_StartRunGold & UI_Btn_QuitCrimsonPill skew

            for (int y = 0; y < h; y++)
            {
                float py = y - h * 0.5f;
                float ny = py / ry; // -1 (bottom) .. +1 (top)
                float slantX = ny * maxSlantPx;

                for (int x = 0; x < w; x++)
                {
                    float px = x - w * 0.5f - slantX;
                    float qx = Mathf.Abs(px) - (rx - rad);
                    float qy = Mathf.Abs(py) - (ry - rad);
                    float dist = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f))
                               + Mathf.Min(Mathf.Max(qx, qy), 0f) - rad;

                    float inside = 1f - HermiteStep(-1.4f, 1.4f, dist);
                    float u = Mathf.Clamp01(x / (float)w);
                    float v = Mathf.Clamp01(y / (float)h);
                    float rimMix = isHeroGoldCyan
                        ? HermiteStep(-0.05f, 0.85f, v * 0.72f + (1f - u) * 0.42f)
                        : HermiteStep(0.0f, 1.0f, u * 0.6f + v * 0.4f);
                    Color activeGlowCol = Color.Lerp(botRightGlowCol, topLeftGlowCol, rimMix);

                    // Soft outer glow fading smoothly to exact 0 well inside texture bounds (zero rectangular patch!)
                    float outerRim = Mathf.Exp(-(dist * dist) / 4.2f);
                    float marginFade = 1f - HermiteStep(maxGlowDist * 0.35f, maxGlowDist, Mathf.Max(dist, 0f));
                    float outerHalo = dist > -1f ? Mathf.Exp(-Mathf.Max(dist, 0f) / 7.5f) * (isHoverOverlayOnly ? 0.85f : 0.48f) * marginFade : 0f;
                    float innerLine = Mathf.Exp(-((dist + 7.5f) * (dist + 7.5f)) / 1.8f) * (dist < -1.5f ? 1f : 0f);

                    if (isHoverOverlayOnly)
                    {
                        float innerFade = dist < 0f ? Mathf.Exp(dist / 11f) * 0.42f * inside : 0f;
                        float glowA = Mathf.Clamp01(Mathf.Max(outerRim * 0.96f, Mathf.Max(outerHalo, Mathf.Max(innerLine * 0.90f, innerFade))));
                        Color hCol = Color.Lerp(activeGlowCol, innerHairlineCol, Mathf.Clamp01(innerLine + innerFade * 0.4f));
                        hCol.a = glowA * marginFade;
                        cols[y * w + x] = hCol;
                        continue;
                    }

                    // Frosted translucent glass body matching Retry Menu alpha (~0.66-0.72)
                    float grain = (MicroNoise(x, y) - 0.5f) * 0.020f;
                    float radialCenter = Mathf.Exp(-(px * px) / (rx * rx * 0.58f) - (py * py) / (ry * ry * 0.90f));
                    float topSheen = HermiteStep(0.25f, 0.98f, ny) * 0.11f;
                    Color glassBody = Color.Lerp(fillDark, fillLight, v * 0.52f + radialCenter * 0.48f);
                    glassBody.r = Mathf.Clamp01(glassBody.r + grain + topSheen * 0.75f);
                    glassBody.g = Mathf.Clamp01(glassBody.g + grain + topSheen * 0.95f);
                    glassBody.b = Mathf.Clamp01(glassBody.b + grain + topSheen * 1.15f);
                    float bodyA = glassBody.a * inside;

                    // Subtle inner edge rim mist
                    float innerMist = (dist < -6f ? Mathf.Exp((dist + 6f) / 14f) : 0f) * (isHeroGoldCyan ? 0.34f : 0.18f) * inside;
                    glassBody = Color.Lerp(glassBody, innerHairlineCol, innerMist);

                    Color col = glassBody;
                    if (inside < 0.30f) col = activeGlowCol;
                    col = Color.Lerp(col, activeGlowCol, Mathf.Clamp01(outerRim * 0.95f));
                    col = Color.Lerp(col, innerHairlineCol, Mathf.Clamp01(innerLine * 0.85f));
                    col.a = Mathf.Clamp01(Mathf.Max(bodyA, Mathf.Max(outerRim * activeGlowCol.a, Mathf.Max(innerLine * innerHairlineCol.a, outerHalo * activeGlowCol.a))));
                    cols[y * w + x] = col;
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static void CreatePauseBadgeTexture(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];
            float half = size * 0.5f;
            float boxR = size * 0.37f;
            float cr = 18f;

            for (int y = 0; y < size; y++)
            {
                float py = y - half;
                for (int x = 0; x < size; x++)
                {
                    float px = x - half;
                    float qx = Mathf.Abs(px) - (boxR - cr);
                    float qy = Mathf.Abs(py) - (boxR - cr);
                    float dist = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f)) + Mathf.Min(Mathf.Max(qx, qy), 0f) - cr;

                    float inside = 1f - HermiteStep(-1.4f, 1.4f, dist);
                    float outerBorder = Mathf.Exp(-(dist * dist) / 4.2f);
                    float innerLine = Mathf.Exp(-((dist + 6.5f) * (dist + 6.5f)) / 2.2f) * (dist < -1.5f ? 1f : 0f);
                    float outerGlow = dist > 0f ? Mathf.Exp(-dist / 5.5f) * 0.45f : 0f;
                    float fill = inside * 0.38f;

                    // Vertical pause bars ||
                    bool inBarL = Mathf.Abs(px + size * 0.092f) <= size * 0.046f && Mathf.Abs(py) <= size * 0.165f;
                    bool inBarR = Mathf.Abs(px - size * 0.092f) <= size * 0.046f && Mathf.Abs(py) <= size * 0.165f;
                    float barAlpha = (inBarL || inBarR) ? 1f : 0f;

                    Color c = new Color(0.18f, 0.72f, 0.90f, fill);
                    if (inside < 0.35f) c = new Color(0.45f, 0.94f, 1.0f, 1f);
                    c = Color.Lerp(c, new Color(0.48f, 0.95f, 1.0f, 1f), Mathf.Clamp01(outerBorder * 0.95f));
                    c = Color.Lerp(c, new Color(0.78f, 0.98f, 1.0f, 1f), Mathf.Clamp01(innerLine * 0.85f));
                    c = Color.Lerp(c, Color.white, barAlpha);
                    c.a = Mathf.Clamp01(Mathf.Max(fill, Mathf.Max(outerBorder, Mathf.Max(innerLine * 0.85f, Mathf.Max(outerGlow, barAlpha)))));
                    cols[y * size + x] = c;
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static float CapsuleSDF(Vector2 p, float halfSpanX, float radius)
        {
            float cx = Mathf.Clamp(p.x, -halfSpanX, halfSpanX);
            return Vector2.Distance(p, new Vector2(cx, 0f)) - radius;
        }

        private static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 pa = p - a, ba = b - a;
            float h = Mathf.Clamp01(Vector2.Dot(pa, ba) / Mathf.Max(1e-6f, Vector2.Dot(ba, ba)));
            return Vector2.Distance(pa, ba * h);
        }

        private static float PolyDist(Vector2 p, Vector2[] pts, bool closed = false)
        {
            float minD = float.MaxValue;
            int count = closed ? pts.Length : pts.Length - 1;
            for (int i = 0; i < count; i++)
                minD = Mathf.Min(minD, SegDist(p, pts[i], pts[(i + 1) % pts.Length]));
            return minD;
        }

        private static float StrokeAA(float dist, float halfStroke, float feather = 0.022f)
            => 1f - HermiteStep(halfStroke - feather, halfStroke + feather, dist);

        private static void CreateRoundedTrackTexture(string path, int w, int h, bool isFill)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var cols = new Color[w * h];
            float pad = isFill ? 11f : 14f;
            float rad = (h * 0.5f) - pad;
            float halfSpanX = (w * 0.5f) - pad - rad;

            for (int y = 0; y < h; y++)
            {
                float py = y - h * 0.5f;
                float ny = py / Mathf.Max(1f, rad); // -1..+1 inside pill
                for (int x = 0; x < w; x++)
                {
                    float px = x - w * 0.5f;
                    float d = CapsuleSDF(new Vector2(px, py), halfSpanX, rad);

                    if (!isFill)
                    {
                        float inside = 1f - HermiteStep(-1.3f, 1.3f, d);
                        float rim = Mathf.Exp(-(d * d) / 3.8f);
                        float innerLine = Mathf.Exp(-((d + 3.2f) * (d + 3.2f)) / 2.2f) * (d < -0.8f ? 1f : 0f);
                        float marginFade = 1f - HermiteStep(4f, pad - 2f, Mathf.Max(d, 0f));
                        float outerHalo = d > -0.5f ? Mathf.Exp(-Mathf.Max(d, 0f) / 3.5f) * 0.45f * marginFade : 0f;

                        Color trackCore = new Color(0.03f, 0.09f, 0.16f, 0.54f);
                        Color rimCol = new Color(0.45f, 0.88f, 0.99f, 0.96f);
                        Color innerCol = new Color(0.70f, 0.95f, 1.00f, 0.72f);

                        Color c = trackCore;
                        if (inside < 0.35f) c = rimCol;
                        c = Color.Lerp(c, rimCol, Mathf.Clamp01(rim * 0.95f));
                        c = Color.Lerp(c, innerCol, Mathf.Clamp01(innerLine * 0.65f));
                        c.a = Mathf.Clamp01(Mathf.Max(trackCore.a * inside, Mathf.Max(rim * rimCol.a, Mathf.Max(innerLine * innerCol.a, outerHalo))));
                        cols[y * w + x] = c;
                    }
                    else
                    {
                        float inside = 1f - HermiteStep(-1.3f, 1.3f, d);
                        float marginFade = 1f - HermiteStep(3f, pad - 1.5f, Mathf.Max(d, 0f));
                        float outerGlow = d > -0.5f ? Mathf.Exp(-Mathf.Max(d, 0f) / 3.2f) * 0.65f * marginFade : 0f;
                        float topSpec = HermiteStep(0.0f, 0.85f, ny) * 0.32f;

                        Color fillCore = Color.Lerp(
                            new Color(0.16f, 0.78f, 0.96f, 0.95f),
                            new Color(0.68f, 0.98f, 1.00f, 0.98f),
                            Mathf.Clamp01(0.35f + topSpec));
                        Color glowCol = new Color(0.34f, 0.92f, 1.00f, 1.0f);
                        Color c = inside > 0.3f ? fillCore : glowCol;
                        c.a = Mathf.Clamp01(Mathf.Max(fillCore.a * inside, outerGlow));
                        cols[y * w + x] = c;
                    }
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            if (!isFill)
                SavePngAsSprite(path, tex, new Vector4(pad + rad + 4f, 0f, pad + rad + 4f, 0f));
            else
                SavePngAsSprite(path, tex);
        }

        private static void CreateSimpleCarIcon(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];

            Vector2[] roof = {
                new Vector2(-0.56f, 0.14f), new Vector2(-0.34f, 0.50f),
                new Vector2(0.34f, 0.50f), new Vector2(0.56f, 0.14f)
            };
            Vector2[] body = {
                new Vector2(-0.62f, 0.14f), new Vector2(-0.70f, -0.06f), new Vector2(-0.66f, -0.32f),
                new Vector2(0.66f, -0.32f), new Vector2(0.70f, -0.06f), new Vector2(0.62f, 0.14f)
            };

            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)size) * 2f - 1f;
                    Vector2 p = new Vector2(nx, ny);

                    float d = PolyDist(p, roof, false);
                    d = Mathf.Min(d, PolyDist(p, body, true));
                    // Side mirrors
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.60f, 0.15f), new Vector2(-0.74f, 0.21f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(0.60f, 0.15f), new Vector2(0.74f, 0.21f)));
                    // Tires below bumper
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.58f, -0.42f), new Vector2(-0.38f, -0.42f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(0.38f, -0.42f), new Vector2(0.58f, -0.42f)));
                    // Headlights & grille bar
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.52f, -0.08f), new Vector2(-0.32f, -0.04f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(0.32f, -0.04f), new Vector2(0.52f, -0.08f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.18f, -0.14f), new Vector2(0.18f, -0.14f)));

                    float a = StrokeAA(d, 0.042f);
                    cols[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static void CreateSimpleRoadIcon(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];

            // Sleek racing circuit loop + turn arrow markers matching reference Track outline icon
            Vector2[] trackLoop = {
                new Vector2(-0.46f, -0.32f), new Vector2(-0.46f, 0.34f),
                new Vector2(-0.30f, 0.56f),  new Vector2(0.24f, 0.56f),
                new Vector2(0.48f, 0.34f),   new Vector2(0.18f, 0.06f),
                new Vector2(0.52f, -0.22f),  new Vector2(0.34f, -0.50f),
                new Vector2(-0.24f, -0.50f)
            };

            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)size) * 2f - 1f;
                    Vector2 p = new Vector2(nx, ny);

                    float d = PolyDist(p, trackLoop, false);
                    // Clean start/direction arrowheads at top-left and bottom
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.46f, 0.34f), new Vector2(-0.58f, 0.18f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.46f, 0.34f), new Vector2(-0.34f, 0.18f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.24f, -0.50f), new Vector2(-0.10f, -0.38f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.24f, -0.50f), new Vector2(-0.10f, -0.62f)));

                    float a = StrokeAA(d, 0.044f);
                    cols[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static void CreateSimpleTrafficIcon(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];

            // Crisp twin-car vector line-art (front sedan + subtle rear car offset behind)
            Vector2[] frontRoof = {
                new Vector2(-0.58f, -0.02f), new Vector2(-0.40f, 0.30f),
                new Vector2(0.18f, 0.30f),   new Vector2(0.36f, -0.02f)
            };
            Vector2[] frontBody = {
                new Vector2(-0.64f, -0.02f), new Vector2(-0.66f, -0.42f),
                new Vector2(0.42f, -0.42f),  new Vector2(0.40f, -0.02f)
            };
            Vector2[] rearCar = {
                new Vector2(-0.08f, 0.30f), new Vector2(0.08f, 0.56f),
                new Vector2(0.56f, 0.56f),  new Vector2(0.72f, 0.24f),
                new Vector2(0.72f, -0.04f), new Vector2(0.44f, -0.04f)
            };

            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)size) * 2f - 1f;
                    Vector2 p = new Vector2(nx, ny);

                    float d = PolyDist(p, frontRoof, false);
                    d = Mathf.Min(d, PolyDist(p, frontBody, true));
                    d = Mathf.Min(d, PolyDist(p, rearCar, false));
                    // Headlight dots / grille slats & wheels
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.50f, -0.20f), new Vector2(-0.34f, -0.20f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(0.12f, -0.20f), new Vector2(0.28f, -0.20f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.20f, -0.24f), new Vector2(-0.02f, -0.24f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(-0.58f, -0.52f), new Vector2(-0.38f, -0.52f)));
                    d = Mathf.Min(d, SegDist(p, new Vector2(0.16f, -0.52f), new Vector2(0.36f, -0.52f)));

                    float a = StrokeAA(d, 0.042f);
                    cols[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static void CreatePauseGearIcon(string path, int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var cols = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ny = (y / (float)size) * 2f - 1f;
                for (int x = 0; x < size; x++)
                {
                    float nx = (x / (float)size) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);

                    float outerRing = Mathf.Clamp01((0.58f - r) * 18f) * Mathf.Clamp01((r - 0.26f) * 18f);
                    float toothSector = Mathf.Cos(ang * 8f);
                    float tooth = Mathf.Clamp01((toothSector - 0.18f) * 10f) * Mathf.Clamp01((0.78f - r) * 18f) * Mathf.Clamp01((r - 0.50f) * 18f);
                    float a = Mathf.Clamp01(Mathf.Max(outerRing, tooth));
                    cols[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(cols);
            tex.Apply();
            SavePngAsSprite(path, tex);
        }

        private static RenderTexture EnsureRT(string path, int w, int h)
        {
            var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt == null || rt.width != w || rt.height != h || rt.depth < 16 || !rt.useMipMap || rt.filterMode != FilterMode.Trilinear || rt.anisoLevel < 4)
            {
                if (rt != null) AssetDatabase.DeleteAsset(path);
                rt = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32)
                {
                    name = Path.GetFileNameWithoutExtension(path),
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    useMipMap = true,
                    autoGenerateMips = true,
                    anisoLevel = 4
                };
                rt.Create();
                AssetDatabase.CreateAsset(rt, path);
            }
            return rt;
        }

        private static Material EnsureCurvedMat(string path, Shader sh, RenderTexture rt, Color glassTint, Color edgeGlow, float featherSide, float alphaMult)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(sh) { name = Path.GetFileNameWithoutExtension(path) };
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != sh)
            {
                mat.shader = sh;
            }
            mat.SetTexture("_MainTex", rt);
            mat.SetColor("_GlassTint", glassTint);
            mat.SetColor("_EdgeGlowColor", edgeGlow);
            mat.SetFloat("_FeatherSize", 0.01f);
            mat.SetFloat("_CornerRadius", featherSide != 0f ? 0.04f : 0f);
            mat.SetFloat("_FeatherSide", featherSide);
            mat.SetFloat("_AlphaMult", alphaMult);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static (Camera cam, Canvas canvas, GraphicRaycaster gr) CreateOffscreenStage(Transform stageParent, string prefix, Vector3 offset, int w, int h, RenderTexture rt)
        {
            var camGo = new GameObject($"{prefix}_UICam");
            camGo.transform.SetParent(stageParent, false);
            camGo.transform.localPosition = offset + new Vector3(0f, 0f, -0.50f);
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            cam.cullingMask = 1 << 5;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 5f;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            cam.targetTexture = rt;
            cam.enabled = false;

            var canvasGo = new GameObject($"{prefix}_Canvas", typeof(RectTransform));
            canvasGo.layer = 5;
            canvasGo.transform.SetParent(stageParent, false);
            canvasGo.transform.localPosition = offset;
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = 0.5f;
            var cRt = canvas.GetComponent<RectTransform>();
            cRt.sizeDelta = new Vector2(w, h);

            var gr = canvasGo.AddComponent<GraphicRaycaster>();
            return (cam, canvas, gr);
        }

        private static GameObject CreateCurvedPanel(
            Transform parent, string name, Vector3 localPos, Quaternion localRot, float scale,
            float radius, float arcDeg, float height, Material mat,
            Camera uiCam, Canvas uiCanvas, GraphicRaycaster gr, RenderTexture rt,
            Transform rayOrigin, bool interactive)
        {
            var go = new GameObject(name);
            go.layer = 5;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = Vector3.one * scale;

            go.AddComponent<MeshFilter>();
            var mr = go.AddComponent<MeshRenderer>();
            var panel = go.AddComponent<CurvedSpatialPanel>();
            panel.BuildMesh(radius, arcDeg, height, 36, 8);
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;

            var surface = go.AddComponent<CurvedSpatialSurface>();
            var bridge = go.AddComponent<CurvedUIBridge>();
            bridge.Initialize(uiCam, uiCanvas, gr, panel, rt, rayOrigin);

            if (interactive)
            {
                var rayInt = go.AddComponent<RayInteractable>();
                rayInt.InjectAllRayInteractable(surface);
                rayInt.InjectOptionalPointableElement(bridge);

                var pokeInt = go.AddComponent<PokeInteractable>();
                pokeInt.InjectAllPokeInteractable(surface);
                pokeInt.InjectOptionalPointableElement(bridge);
            }
            return go;
        }

        private static Sprite LoadSprite(string fileName) => AssetDatabase.LoadAssetAtPath<Sprite>(SpritesRoot + fileName);

        private static Image CreateImage(Transform parent, string name, Sprite sprite, Color color, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            var img = go.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        private static TMP_Text CreateTMP(Transform parent, string name, string text, TMP_FontAsset font, float size, FontStyles style, Color color, TextAlignmentOptions align, Vector2 pos, Vector2 bounds)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = bounds;
            var tmp = go.AddComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = size;
            tmp.fontStyle = style;
            tmp.color = color;
            tmp.alignment = align;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.raycastTarget = false;
            return tmp;
        }

        private static GameObject CreateButtonWithGlow(Transform parent, string name, Sprite bg, Sprite hoverGlow, Vector2 pos, Vector2 size, float idleGlowAlpha, out Button button)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            var rt = go.GetComponent<RectTransform>();
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            var bgImg = go.AddComponent<Image>();
            bgImg.sprite = bg;
            bgImg.color = Color.white;
            bgImg.raycastTarget = true;

            button = go.AddComponent<Button>();
            button.targetGraphic = bgImg;
            button.transition = Selectable.Transition.None;

            var hoverImg = CreateImage(go.transform, "HoverGlow", hoverGlow, new Color(1f, 1f, 1f, idleGlowAlpha), Vector2.zero, size);
            var glowCtrl = go.AddComponent<SpatialButtonHoverGlow>();
            glowCtrl.Configure(hoverImg, idleGlowAlpha, 1f, 1.035f);
            return go;
        }
    }
}
