using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using Oculus.Interaction;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Routes Meta XR Ray and Poke PointerEvents onto a standard WorldSpace Unity Canvas
    /// in full 360-degree VR space (independent of head camera viewport clipping),
    /// while InputSystemUIInputModule handles Mouse input directly via GraphicRaycaster.
    /// </summary>
    [RequireComponent(typeof(Canvas), typeof(GraphicRaycaster))]
    public class WorldCanvasPointableBridge : MonoBehaviour, IPointableElement
    {
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private GraphicRaycaster raycaster;

        private readonly SpatialPointerDispatcher dispatcher = new SpatialPointerDispatcher();
        public event Action<PointerEvent> WhenPointerEventRaised = delegate { };

        private void Awake()
        {
            if (targetCanvas == null) targetCanvas = GetComponent<Canvas>();
            if (raycaster == null) raycaster = GetComponent<GraphicRaycaster>();
        }

        private void OnDisable() => dispatcher.ClearAll();

        public void ProcessPointerEvent(PointerEvent evt)
        {
            if (!Application.isPlaying || targetCanvas == null)
            {
                WhenPointerEventRaised(evt);
                return;
            }

            dispatcher.ProcessPointableEvent(
                evt,
                raycaster,
                worldPt =>
                {
                    Vector3 lp = targetCanvas.transform.InverseTransformPoint(worldPt);
                    return (true, new Vector2(lp.x, lp.y));
                },
                FindTopmostGraphicAtWorldPoint);

            WhenPointerEventRaised(evt);
        }

        private GameObject FindTopmostGraphicAtWorldPoint(Vector3 worldPt)
        {
            IList<Graphic> graphics = GraphicRegistry.GetRaycastableGraphicsForCanvas(targetCanvas);
            if (graphics == null) return null;

            GameObject best = null;
            int bestDepth = int.MinValue;
            for (int i = 0; i < graphics.Count; i++)
            {
                Graphic g = graphics[i];
                if (g == null || !g.isActiveAndEnabled || !g.raycastTarget || g.depth < bestDepth)
                    continue;

                Vector3 localPt = g.rectTransform.InverseTransformPoint(worldPt);
                if (g.rectTransform.rect.Contains(new Vector2(localPt.x, localPt.y)))
                {
                    bestDepth = g.depth;
                    best = g.gameObject;
                }
            }
            return best;
        }
    }
}
