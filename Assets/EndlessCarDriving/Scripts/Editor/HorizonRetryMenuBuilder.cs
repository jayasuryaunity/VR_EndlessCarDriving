using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Oculus.Interaction;
using Oculus.Interaction.Surfaces;
using EndlessCarDriving.Core;
using EndlessCarDriving.UI;
using EndlessCarDriving.Vehicle;

namespace EndlessCarDriving.EditorTools
{
    /// <summary>
    /// Builds and wires the 180-degree curved panoramic VR Crash / Retry Menu matching the Main Menu aesthetic:
    /// Left Wing (RUN SUMMARY), Center (IMPACT DETECTED banner + RETRY RUN + QUIT TO MENU + [A]/Trigger Quick Restart),
    /// and Right Wing (XP & REWARDS + Credits + Live Daily Quests).
    /// </summary>
    public static class HorizonRetryMenuBuilder
    {
        private const string SpritesRoot = "Assets/EndlessCarDriving/UI/Sprites/";
        private const string RtRoot = "Assets/EndlessCarDriving/UI/RenderTextures/";
        private const string MatRoot = "Assets/EndlessCarDriving/Materials/";
        private const string FontPath = "Assets/EndlessCarDriving/UI/Fonts/ARIALNB SDF.asset";

        [MenuItem("EndlessCarDriving/Build Panoramic Retry Menu")]
        public static void BuildPanoramicRetryMenu()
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

            // Ensure persistent RT & Material assets
            var rtLeft = EnsureRT(RtRoot + "RT_RetryLeftWing.renderTexture", 1200, 1240);
            var rtRight = EnsureRT(RtRoot + "RT_RetryRightWing.renderTexture", 1200, 1240);
            var rtCenter = EnsureRT(RtRoot + "RT_RetryCenter.renderTexture", 1760, 1240);

            Shader curvedShader = Shader.Find("EndlessCarDriving/URPCurvedSpatialUI");
            var matLeft = EnsureCurvedMat(MatRoot + "Mat_Curved_RetryLeftWing.mat", curvedShader, rtLeft,
                new Color(0.030f, 0.110f, 0.190f, 0.40f), new Color(0.54f, 0.94f, 1.0f, 0.78f), 1.0f, 1.5f);
            var matRight = EnsureCurvedMat(MatRoot + "Mat_Curved_RetryRightWing.mat", curvedShader, rtRight,
                new Color(0.031f, 0.110f, 0.188f, 0.40f), new Color(0.541f, 0.941f, 1.0f, 0.78f), -1.0f, 1.5f);
            var matCenter = EnsureCurvedMat(MatRoot + "Mat_Curved_RetryCenter.mat", curvedShader, rtCenter,
                Color.clear, Color.clear, 0.0f, 1.0f);

            // Destroy prior PanoramicRetryMenu cleanly for idempotent rebuilds
            Transform parentTransform = uiRoot.transform;
            var existing = parentTransform.Find("PanoramicRetryMenu");
            if (existing != null) Object.DestroyImmediate(existing.gameObject);

            // Match PanoramicStartMenu placement exactly
            var retryRoot = new GameObject("PanoramicRetryMenu");
            retryRoot.transform.SetParent(parentTransform, false);
            retryRoot.transform.localPosition = Vector3.zero;
            retryRoot.transform.localRotation = Quaternion.identity;
            retryRoot.transform.localScale = Vector3.one;

            var retryController = retryRoot.AddComponent<HorizonSpatialRetryUI>();

            // Curved mesh driver anchor inside cockpit
            var anchor = new GameObject("RetryPanoramicAnchor");
            anchor.layer = 5;
            anchor.transform.SetParent(retryRoot.transform, false);
            anchor.transform.localPosition = new Vector3(-0.46f, 1.38f, -0.30f);
            anchor.transform.localRotation = Quaternion.identity;

            // Offscreen UI rendering stage isolated at Y=-140
            var stage = new GameObject("OffscreenRetryUIStage");
            stage.transform.SetParent(retryRoot.transform, false);
            stage.transform.localPosition = new Vector3(0f, -140f, 0f);

            // Resolve right-hand ray origin cleanly (same fallback used on Main Menu)
            Transform vrRayOrigin = GameObject.Find("RightControllerAnchor")?.transform;

            // 1. Create the 3 Offscreen Cameras & Canvases + 3D Curved Panels
            var (leftCam, leftCanvas, leftGr) = CreateOffscreenStage(stage.transform, "RetryLeftWing", new Vector3(0f, 0f, 0f), 1200, 1240, rtLeft);
            var (rightCam, rightCanvas, rightGr) = CreateOffscreenStage(stage.transform, "RetryRightWing", new Vector3(3f, 0f, 0f), 1200, 1240, rtRight);
            var (centerCam, centerCanvas, centerGr) = CreateOffscreenStage(stage.transform, "RetryCenter", new Vector3(6f, 0f, 0f), 1760, 1240, rtCenter);

            var leftMesh = CreateCurvedPanel(anchor.transform, "RetryLeftWing_CurvedMesh",
                new Vector3(-0.375f, 0.025f, 0.445f), Quaternion.Euler(0f, 320.5f, 0f), 1.32f,
                0.42f, 38f, 0.270f, matLeft, leftCam, leftCanvas, leftGr, rtLeft, vrRayOrigin, interactive: false);

            var rightMesh = CreateCurvedPanel(anchor.transform, "RetryRightWing_CurvedMesh",
                new Vector3(0.375f, 0.025f, 0.445f), Quaternion.Euler(0f, 39.5f, 0f), 1.32f,
                0.42f, 38f, 0.270f, matRight, rightCam, rightCanvas, rightGr, rtRight, vrRayOrigin, interactive: false);

            var centerMesh = CreateCurvedPanel(anchor.transform, "RetryCenter_CurvedMesh",
                new Vector3(0.0f, 0.068f, 0.545f), Quaternion.identity, 1.98f,
                0.36f, 40f, 0.168f, matCenter, centerCam, centerCanvas, centerGr, rtCenter, vrRayOrigin, interactive: true);

            // Load sprites cleanly
            var divSprite = LoadSprite("UI_DividerLine_Feathered.png");
            var avaSprite = LoadSprite("Avatar_Player.png");
            var segGold = LoadSprite("UI_SegBar_Gold.png");
            var segTip = LoadSprite("UI_SegBar_GoldTip.png");
            var segEmpty = LoadSprite("UI_SegBar_Empty.png");
            var cyanDot = LoadSprite("UI_CyanDot.png");
            var goldBtn = LoadSprite("UI_Btn_StartRunGold.png");
            var goldBtnHover = LoadSprite("UI_Btn_StartRunGold_Hover.png");
            var quitBtn = LoadSprite("UI_Btn_QuitCrimsonPill.png");
            var quitBtnHover = LoadSprite("UI_Btn_QuitCrimsonPill_Hover.png");
            var bannerBg = LoadSprite("UI_Banner_ImpactCrashed.png");
            var warnTri = LoadSprite("Icon_WarningTriangleWhite.png");
            var retryIco = LoadSprite("Icon_RetryWhite.png");
            var exitIco = LoadSprite("Icon_ExitDoorWhite.png");
            var highScorePill = LoadSprite("UI_Badge_HighScoreGold.png");

            // 2. Populate LEFT WING (RUN SUMMARY) - shifted neatly inside visible left glass zone (-480..+320)
            var leftT = leftCanvas.transform;
            CreateTMP(leftT, "RunSummaryHeader", "RUN SUMMARY", font, 54f, FontStyles.Bold,
                new Color(0.96f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, 485f), new Vector2(680f, 70f));
            CreateImage(leftT, "HeaderDiv", divSprite, new Color(1f, 1f, 1f, 0.92f), new Vector2(-60f, 430f), new Vector2(840f, 14f));

            CreateTMP(leftT, "ScoreLbl", "SCORE:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, 360f), new Vector2(540f, 46f));
            var scoreVal = CreateTMP(leftT, "ScoreVal", "0 pts", font, 54f, FontStyles.Bold,
                new Color(0.98f, 0.78f, 0.30f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-165f, 300f), new Vector2(630f, 68f));

            var hsBadge = CreateImage(leftT, "HighScoreBadge", highScorePill, Color.white, new Vector2(185f, 306f), new Vector2(215f, 64f));
            var hsTxt = CreateTMP(hsBadge.transform, "Lbl", "High Score", font, 30f, FontStyles.Bold,
                new Color(1f, 0.92f, 0.65f, 1f), TextAlignmentOptions.Center, Vector2.zero, new Vector2(195f, 52f));

            CreateImage(leftT, "Div_1", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, 238f), new Vector2(840f, 8f));

            CreateTMP(leftT, "DistLbl", "DISTANCE:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, 180f), new Vector2(540f, 46f));
            var distVal = CreateTMP(leftT, "DistVal", "0.0 KM", font, 54f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, 120f), new Vector2(670f, 68f));

            CreateImage(leftT, "Div_2", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, 58f), new Vector2(840f, 8f));

            CreateTMP(leftT, "NearMissLbl", "NEAR MISSES:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, 0f), new Vector2(540f, 46f));
            var nmVal = CreateTMP(leftT, "NearMissVal", "0", font, 54f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-270f, -60f), new Vector2(420f, 68f));
            var multVal = CreateTMP(leftT, "MultVal", "Multiplier: <color=#F7CA52>x1.0</color>", font, 35f, FontStyles.Bold,
                new Color(0.75f, 0.84f, 0.92f, 1f), TextAlignmentOptions.MidlineRight, new Vector2(115f, -58f), new Vector2(360f, 54f));

            CreateImage(leftT, "Div_3", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, -122f), new Vector2(840f, 8f));

            CreateTMP(leftT, "TopSpdLbl", "TOP SPEED:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, -180f), new Vector2(540f, 46f));
            var topSpdVal = CreateTMP(leftT, "TopSpdVal", "0 KM/H", font, 54f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, -240f), new Vector2(670f, 68f));

            CreateImage(leftT, "Div_4", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(-60f, -302f), new Vector2(840f, 8f));

            CreateTMP(leftT, "BestRunLbl", "BEST RUN:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-210f, -360f), new Vector2(540f, 46f));
            var bestRunVal = CreateTMP(leftT, "BestRunVal", "0.0 KM", font, 54f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-145f, -420f), new Vector2(670f, 68f));

            // 3. Populate RIGHT WING (XP & REWARDS) - shifted neatly inside visible right glass zone (-300..+490)
            var rightT = rightCanvas.transform;
            CreateTMP(rightT, "XpRewardsHeader", "XP & REWARDS", font, 54f, FontStyles.Bold,
                new Color(0.96f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(45f, 485f), new Vector2(680f, 70f));
            CreateImage(rightT, "HeaderDiv", divSprite, new Color(1f, 1f, 1f, 0.92f), new Vector2(75f, 430f), new Vector2(840f, 14f));

            CreateImage(rightT, "PlayerAvatar", avaSprite, Color.white, new Vector2(-235f, 290f), new Vector2(146f, 146f));
            var rankTitle = CreateTMP(rightT, "RankTitleTxt", "<color=#F8B84E>LEVEL 1:</color> <color=#F2F7FC>ROOKIE DRIVER</color>", font, 36f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(190f, 336f), new Vector2(660f, 56f));

            var xpSegs = new Image[10];
            var xpBarGo = new GameObject("XPProgressBar", typeof(RectTransform));
            xpBarGo.layer = 5;
            var xpBarRt = xpBarGo.GetComponent<RectTransform>();
            xpBarRt.SetParent(rightT, false);
            xpBarRt.anchoredPosition = new Vector2(-115f, 276f);
            xpBarRt.sizeDelta = new Vector2(100f, 40f);
            for (int s = 0; s < 10; s++)
            {
                xpSegs[s] = CreateImage(xpBarRt, $"Seg_{s}", segEmpty, Color.white, new Vector2(s * 62f, 0f), new Vector2(68f, 32f));
            }

            var xpDetail = CreateTMP(rightT, "XpDetailTxt", "<color=#F7CA52>+0 XP</color> <color=#9CC2DE>• 0% to Level 2</color>", font, 30f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(190f, 218f), new Vector2(660f, 46f));

            CreateImage(rightT, "Div_R1", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(75f, 146f), new Vector2(840f, 8f));

            CreateTMP(rightT, "CreditsLbl", "CREDITS EARNED:", font, 32f, FontStyles.Bold,
                new Color(0.68f, 0.78f, 0.88f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-15f, 84f), new Vector2(560f, 46f));
            var creditsVal = CreateTMP(rightT, "CreditsVal", "+0 CR", font, 58f, FontStyles.Bold,
                new Color(0.98f, 0.78f, 0.30f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(35f, 16f), new Vector2(660f, 70f));

            CreateImage(rightT, "Div_R2", divSprite, new Color(0.55f, 0.85f, 1f, 0.35f), new Vector2(75f, -52f), new Vector2(840f, 8f));

            CreateTMP(rightT, "DailyQuestsHdr", "DAILY QUESTS:", font, 36f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(-15f, -116f), new Vector2(560f, 50f));

            var q1Dot = CreateImage(rightT, "Q1Dot", cyanDot, Color.white, new Vector2(-280f, -190f), new Vector2(28f, 28f));
            CreateTMP(rightT, "Q1Title", "Overtake 15 Cars", font, 35f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(125f, -190f), new Vector2(760f, 48f));
            var q1Status = CreateTMP(rightT, "Q1Status", "[0/15] - IN PROGRESS (+500 XP)", font, 29f, FontStyles.Bold,
                new Color(0.56f, 0.87f, 0.98f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(145f, -242f), new Vector2(760f, 44f));

            var q2Dot = CreateImage(rightT, "Q2Dot", cyanDot, Color.white, new Vector2(-280f, -326f), new Vector2(28f, 28f));
            CreateTMP(rightT, "Q2Title", "Drive 5,000m", font, 35f, FontStyles.Bold,
                new Color(0.95f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(125f, -326f), new Vector2(760f, 48f));
            var q2Status = CreateTMP(rightT, "Q2Status", "[0m / 5,000m] - IN PROGRESS (+500 XP)", font, 29f, FontStyles.Bold,
                new Color(0.56f, 0.87f, 0.98f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(145f, -378f), new Vector2(760f, 44f));

            // 4. Populate CENTER CANVAS (Banner + RETRY RUN + QUIT TO MENU + Hint)
            var cenT = centerCanvas.transform;
            var bannerImg = CreateImage(cenT, "ImpactDetectedBanner", bannerBg, Color.white, new Vector2(0f, 435f), new Vector2(1540f, 300f));
            CreateImage(bannerImg.transform, "WarningTriIcon", warnTri, Color.white, new Vector2(-525f, 18f), new Vector2(142f, 142f));
            CreateTMP(bannerImg.transform, "BannerTitle", "IMPACT DETECTED  •  CRASHED", font, 62f, FontStyles.Bold,
                new Color(0.98f, 0.98f, 1f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(120f, 42f), new Vector2(1100f, 82f));
            CreateTMP(bannerImg.transform, "BannerSub", "HORIZON DRIVE VR: RUN TERMINATED", font, 33f, FontStyles.Bold,
                new Color(0.96f, 0.80f, 0.80f, 1f), TextAlignmentOptions.MidlineLeft, new Vector2(120f, -26f), new Vector2(1100f, 54f));

            // RETRY RUN Button (Warm luminous golden slanted glass)
            var retryBtnObj = CreateButtonWithGlow(cenT, "RetryRunButton", goldBtn, goldBtnHover,
                new Vector2(0f, 55f), new Vector2(1040f, 275f), 0.35f, out var retryButton);
            CreateImage(retryBtnObj.transform, "Icon", retryIco, Color.white, new Vector2(-205f, 0f), new Vector2(92f, 92f));
            CreateTMP(retryBtnObj.transform, "LabelShadow", "RETRY RUN", font, 72f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.55f), TextAlignmentOptions.MidlineLeft, new Vector2(188f, -3f), new Vector2(640f, 120f));
            CreateTMP(retryBtnObj.transform, "Label", "RETRY RUN", font, 72f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(185f, 0f), new Vector2(640f, 120f));

            // QUIT TO MENU Button (Crimson slanted beveled pill)
            var quitBtnObj = CreateButtonWithGlow(cenT, "QuitToMenuButton", quitBtn, quitBtnHover,
                new Vector2(0f, -200f), new Vector2(850f, 210f), 0.0f, out var quitButton);
            CreateImage(quitBtnObj.transform, "Icon", exitIco, Color.white, new Vector2(-200f, 0f), new Vector2(76f, 76f));
            CreateTMP(quitBtnObj.transform, "LabelShadow", "QUIT TO MENU", font, 52f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.65f), TextAlignmentOptions.MidlineLeft, new Vector2(142f, -2f), new Vector2(560f, 96f));
            CreateTMP(quitBtnObj.transform, "Label", "QUIT TO MENU", font, 52f, FontStyles.Bold,
                Color.white, TextAlignmentOptions.MidlineLeft, new Vector2(140f, 0f), new Vector2(560f, 96f));

            // Quick Restart Hint Line cleanly above steering wheel top rim
            CreateTMP(cenT, "QuickRestartHintShadow", "Press [A] or Trigger to Quick Restart", font, 37f, FontStyles.Bold,
                new Color(0f, 0f, 0f, 0.72f), TextAlignmentOptions.Center, new Vector2(2f, -365f), new Vector2(1140f, 68f));
            CreateTMP(cenT, "QuickRestartHint", "Press <color=#F7D560>[A]</color> or <color=#FFFFFF>Trigger</color> to Quick Restart", font, 37f, FontStyles.Bold,
                new Color(0.88f, 0.94f, 0.99f, 0.96f), TextAlignmentOptions.Center, new Vector2(0f, -363f), new Vector2(1140f, 68f));

            // 5. Serialize all references onto HorizonSpatialRetryUI
            var rso = new SerializedObject(retryController);
            rso.FindProperty("summaryScoreText").objectReferenceValue = scoreVal;
            rso.FindProperty("highScoreBadgeRoot").objectReferenceValue = hsBadge.gameObject;
            rso.FindProperty("highScoreBadgeText").objectReferenceValue = hsTxt;
            rso.FindProperty("summaryDistanceText").objectReferenceValue = distVal;
            rso.FindProperty("summaryNearMissesText").objectReferenceValue = nmVal;
            rso.FindProperty("summaryMultiplierText").objectReferenceValue = multVal;
            rso.FindProperty("summaryTopSpeedText").objectReferenceValue = topSpdVal;
            rso.FindProperty("summaryBestRunText").objectReferenceValue = bestRunVal;

            rso.FindProperty("xpRankTitleText").objectReferenceValue = rankTitle;
            var segProp = rso.FindProperty("xpSegmentImages");
            segProp.arraySize = xpSegs.Length;
            for (int i = 0; i < xpSegs.Length; i++) segProp.GetArrayElementAtIndex(i).objectReferenceValue = xpSegs[i];
            rso.FindProperty("xpSegFilledSprite").objectReferenceValue = segGold;
            rso.FindProperty("xpSegTipSprite").objectReferenceValue = segTip;
            rso.FindProperty("xpSegEmptySprite").objectReferenceValue = segEmpty;
            rso.FindProperty("xpEarnedDetailText").objectReferenceValue = xpDetail;
            rso.FindProperty("creditsEarnedText").objectReferenceValue = creditsVal;
            rso.FindProperty("quest1StatusText").objectReferenceValue = q1Status;
            rso.FindProperty("quest1DotImage").objectReferenceValue = q1Dot;
            rso.FindProperty("quest2StatusText").objectReferenceValue = q2Status;
            rso.FindProperty("quest2DotImage").objectReferenceValue = q2Dot;

            rso.FindProperty("retryRunButton").objectReferenceValue = retryButton;
            rso.FindProperty("quitToMenuButton").objectReferenceValue = quitButton;
            var bridgesProp = rso.FindProperty("curvedBridges");
            bridgesProp.arraySize = 3;
            bridgesProp.GetArrayElementAtIndex(0).objectReferenceValue = leftMesh.GetComponent<CurvedUIBridge>();
            bridgesProp.GetArrayElementAtIndex(1).objectReferenceValue = rightMesh.GetComponent<CurvedUIBridge>();
            bridgesProp.GetArrayElementAtIndex(2).objectReferenceValue = centerMesh.GetComponent<CurvedUIBridge>();
            rso.ApplyModifiedProperties();
            EditorUtility.SetDirty(retryController);

            // Wire HorizonSpatialStartUI & LC500SpeedometerCluster warning icon
            var startSo = new SerializedObject(uiRoot);
            startSo.FindProperty("panoramicRetryUI").objectReferenceValue = retryController;
            startSo.ApplyModifiedProperties();
            EditorUtility.SetDirty(uiRoot);

            var cluster = Object.FindAnyObjectByType<LC500SpeedometerCluster>(FindObjectsInactive.Include);
            if (cluster != null)
            {
                var cso = new SerializedObject(cluster);
                cso.FindProperty("warningTriangleSprite").objectReferenceValue = warnTri;
                cso.ApplyModifiedProperties();
                EditorUtility.SetDirty(cluster);
            }

            // Render previews once cleanly and keep hidden by default at rest (GameState.Menu)
            Canvas.ForceUpdateCanvases();
            leftMesh.GetComponent<CurvedUIBridge>().RenderNow();
            rightMesh.GetComponent<CurvedUIBridge>().RenderNow();
            centerMesh.GetComponent<CurvedUIBridge>().RenderNow();
            retryRoot.SetActive(false);

            AssetDatabase.SaveAssets();
            Debug.Log("Built & wired PanoramicRetryMenu cleanly!");
        }

        private static RenderTexture EnsureRT(string path, int w, int h)
        {
            var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(path);
            if (rt == null || rt.width != w || rt.height != h || rt.depth < 16 || !rt.useMipMap || rt.filterMode != FilterMode.Trilinear || rt.anisoLevel < 4)
            {
                if (rt != null) AssetDatabase.DeleteAsset(path);
                rt = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32)
                {
                    name = System.IO.Path.GetFileNameWithoutExtension(path),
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
                mat = new Material(sh) { name = System.IO.Path.GetFileNameWithoutExtension(path) };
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
            cam.enabled = false; // Driven cleanly by CurvedUIBridge.RenderNow()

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

            var mf = go.AddComponent<MeshFilter>();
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
            glowCtrl.Configure(hoverImg, idleGlowAlpha, 1f, 1.038f);
            return go;
        }
    }
}
