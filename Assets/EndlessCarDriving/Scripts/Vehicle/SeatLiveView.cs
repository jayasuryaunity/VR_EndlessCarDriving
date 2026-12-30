using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace EndlessCarDriving.Vehicle
{
    /// <summary>
    /// The picture in the round window of the seat popup: the seat switches and the player's hand, seen from outside the door.
    /// Only the baked side of the seat and the hand are drawn, straight into a small texture. A camera would cost far more.
    /// </summary>
    public sealed class SeatLiveView
    {
        private const int Size = 512;
        private const float FieldOfView = 19f;
        // In the space of the car, for a driver on the left
        private static readonly Vector3 EyePosition = new Vector3(-1.75f, 0.85f, 0.115f);
        private static readonly Vector3 LookAt = new Vector3(-0.83f, 0.44f, 0.145f);

        private static readonly int ViewProjId = Shader.PropertyToID("_SeatViewProj");
        private static readonly int EyeId = Shader.PropertyToID("_SeatEye");
        private static readonly int KeyDirId = Shader.PropertyToID("_SeatKeyDir");
        private static readonly int FillDirId = Shader.PropertyToID("_SeatFillDir");
        private static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int GainId = Shader.PropertyToID("_Gain");

        private readonly Mesh seatMesh;
        private readonly Material[] seatMaterials;
        private readonly Shader shader;
        private readonly Dictionary<Renderer, Material> handMaterials = new Dictionary<Renderer, Material>();
        private readonly CommandBuffer commands = new CommandBuffer { name = "SeatLiveView" };

        public RenderTexture Texture { get; }

        public static SeatLiveView Create()
        {
            var seat = Resources.Load<GameObject>("SeatUI/SeatSide");
            var shader = Resources.Load<Shader>("SeatUI/SeatLiveView");
            if (seat != null && shader != null) return new SeatLiveView(seat, shader);
            Debug.LogError("[SeatLiveView] Resources/SeatUI is incomplete; run Tools/Endless Car Driving/Rebuild Seat Popup Assets.");
            return null;
        }

        private SeatLiveView(GameObject seat, Shader shader)
        {
            seatMesh = seat.GetComponent<MeshFilter>().sharedMesh;
            seatMaterials = seat.GetComponent<MeshRenderer>().sharedMaterials;
            this.shader = shader;
            Texture = new RenderTexture(Size, Size, 24, RenderTextureFormat.Default)
            {
                name = "RT_SeatLiveView",
                antiAliasing = 4,
                useMipMap = false,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        public void Release()
        {
            commands.Release();
            Texture.Release();
            Object.Destroy(Texture);
            foreach (Material m in handMaterials.Values) Object.Destroy(m);
        }

        /// <summary>The view travels with the seat, so the switches stay in the same place of the picture.</summary>
        public void Render(Transform car, Vector3 seatOffset, bool mirrored, Renderer[] handParts)
        {
            Matrix4x4 seatToWorld = car.localToWorldMatrix * Matrix4x4.TRS(seatOffset, Quaternion.identity, new Vector3(mirrored ? -1f : 1f, 1f, 1f));
            Vector3 eye = seatToWorld.MultiplyPoint3x4(EyePosition);
            Quaternion look = Quaternion.LookRotation(seatToWorld.MultiplyVector(LookAt - EyePosition), car.up);
            Matrix4x4 view = Matrix4x4.Scale(new Vector3(1f, 1f, -1f)) * Matrix4x4.Rotate(Quaternion.Inverse(look));
            Matrix4x4 projection = GL.GetGPUProjectionMatrix(Matrix4x4.Perspective(FieldOfView, 1f, 0.3f, 3f), true);

            commands.Clear();
            commands.SetRenderTarget(Texture);
            commands.ClearRenderTarget(true, true, new Color(0.012f, 0.018f, 0.026f, 1f));
            commands.SetGlobalMatrix(ViewProjId, projection * view);
            commands.SetGlobalVector(EyeId, eye);
            commands.SetGlobalVector(KeyDirId, seatToWorld.MultiplyVector(new Vector3(-0.72f, 0.62f, 0.32f)).normalized);
            commands.SetGlobalVector(FillDirId, seatToWorld.MultiplyVector(new Vector3(-0.60f, -0.15f, -0.78f)).normalized);
            for (int i = 0; i < seatMaterials.Length; i++)
                commands.DrawMesh(seatMesh, seatToWorld, seatMaterials[i], i, 0);

            foreach (Renderer part in handParts)
            {
                if (part == null || !part.enabled || !part.gameObject.activeInHierarchy) continue;
                commands.DrawRenderer(part, HandMaterial(part), 0, 0);
            }
            Graphics.ExecuteCommandBuffer(commands);
        }

        private Material HandMaterial(Renderer part)
        {
            if (handMaterials.TryGetValue(part, out Material m)) return m;
            m = new Material(shader) { name = "RuntimeMat_SeatViewHand" };
            m.SetFloat(GainId, 1.5f);
            Material own = part.sharedMaterial;
            if (own != null && own.HasProperty(BaseMapId)) m.SetTexture(BaseMapId, own.GetTexture(BaseMapId));
            if (own != null && own.HasProperty(BaseColorId)) m.SetColor(BaseColorId, own.GetColor(BaseColorId));
            return handMaterials[part] = m;
        }
    }
}