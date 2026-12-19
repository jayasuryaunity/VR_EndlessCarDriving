using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Oculus.Interaction;

namespace EndlessCarDriving.UI
{
    /// <summary>
    /// Shared per-pointer UI event dispatcher translating world hits (Mouse, Meta VR Ray,
    /// Meta Hand/Controller Poke) into full UGUI hover, press, drag, and click events.
    /// </summary>
    public sealed class SpatialPointerDispatcher
    {
        public const int MousePointerId = -999;

        private sealed class PointerState
        {
            public PointerEventData eventData;
            public GameObject hoveredTarget;
            public GameObject pressedObj;
            public Vector2 lastPos;
            public bool isPressed;
            public bool hasPos;
        }

        private readonly Dictionary<int, PointerState> states = new Dictionary<int, PointerState>();
        private readonly List<RaycastResult> results = new List<RaycastResult>();
        private readonly List<int> tempKeys = new List<int>();

        public bool HasAnyActivePointerExcept(int excludedPointerId)
        {
            foreach (var kv in states)
            {
                if (kv.Key != excludedPointerId && (kv.Value.hoveredTarget != null || kv.Value.isPressed))
                    return true;
            }
            return false;
        }

        public void ProcessPointableEvent(
            PointerEvent evt,
            GraphicRaycaster raycaster,
            Func<Vector3, (bool hit, Vector2 canvasPos)> worldToCanvasPos,
            Func<Vector3, GameObject> directWorldGraphicHit = null)
        {
            if (raycaster == null || EventSystem.current == null || worldToCanvasPos == null)
                return;

            if (evt.Type == PointerEventType.Unhover || evt.Type == PointerEventType.Cancel)
            {
                CancelPointer(evt.Identifier);
                return;
            }

            var (hit, canvasPos) = worldToCanvasPos(evt.Pose.position);
            bool down = evt.Type == PointerEventType.Select;
            bool up = evt.Type == PointerEventType.Unselect;
            states.TryGetValue(evt.Identifier, out var existing);
            bool held = down || (!up && existing != null && existing.isPressed);
            GameObject overrideHit = (hit && directWorldGraphicHit != null) ? directWorldGraphicHit(evt.Pose.position) : null;

            UpdatePointer(evt.Identifier, hit, canvasPos, raycaster, down, held, up, overrideHit);
        }

        public void UpdatePointer(
            int pointerId,
            bool hitSurface,
            Vector2 canvasPos,
            GraphicRaycaster raycaster,
            bool pressedThisFrame,
            bool isHeld,
            bool releasedThisFrame,
            GameObject overrideHitGo = null)
        {
            if (raycaster == null || EventSystem.current == null)
                return;

            if (!states.TryGetValue(pointerId, out var state))
            {
                if (!hitSurface && !pressedThisFrame && !releasedThisFrame)
                    return;

                state = new PointerState
                {
                    eventData = new PointerEventData(EventSystem.current)
                    {
                        pointerId = pointerId,
                        button = PointerEventData.InputButton.Left
                    }
                };
                states[pointerId] = state;
            }

            var ped = state.eventData;
            ped.button = PointerEventData.InputButton.Left;
            ped.delta = state.hasPos ? (canvasPos - state.lastPos) : Vector2.zero;
            ped.position = canvasPos;
            state.lastPos = canvasPos;
            state.hasPos = true;

            if (!hitSurface)
            {
                ClearHover(state);
                if (releasedThisFrame)
                    ReleasePointer(state, null);
                if (!state.isPressed && state.hoveredTarget == null)
                    states.Remove(pointerId);
                return;
            }

            RaycastResult topResult;
            if (overrideHitGo != null)
            {
                topResult = new RaycastResult
                {
                    gameObject = overrideHitGo,
                    module = raycaster,
                    screenPosition = canvasPos
                };
            }
            else
            {
                results.Clear();
                raycaster.Raycast(ped, results);
                topResult = results.Count > 0 ? results[0] : default;
            }
            GameObject topHitGo = topResult.gameObject;
            ped.pointerCurrentRaycast = topResult;

            GameObject hoverTarget = ResolveHoverTarget(topHitGo);
            UpdateHover(state, hoverTarget);

            if (pressedThisFrame && topHitGo != null)
            {
                ped.pressPosition = canvasPos;
                ped.pointerPressRaycast = topResult;
                state.pressedObj = ExecuteEvents.ExecuteHierarchy(topHitGo, ped, ExecuteEvents.pointerDownHandler);
                if (state.pressedObj == null) state.pressedObj = topHitGo;
                ped.pointerPress = state.pressedObj;
                ped.rawPointerPress = topHitGo;
                state.isPressed = true;
                ExecuteEvents.ExecuteHierarchy(topHitGo, ped, ExecuteEvents.selectHandler);
            }

            if ((isHeld || state.isPressed) && state.pressedObj != null)
            {
                ped.dragging = true;
                ExecuteEvents.ExecuteHierarchy(state.pressedObj, ped, ExecuteEvents.dragHandler);
            }

            if (releasedThisFrame)
                ReleasePointer(state, topHitGo);
        }

        public void CancelPointer(int pointerId)
        {
            if (!states.TryGetValue(pointerId, out var state)) return;
            ClearHover(state);
            if (state.pressedObj != null)
            {
                ExecuteEvents.ExecuteHierarchy(state.pressedObj, state.eventData, ExecuteEvents.pointerUpHandler);
                state.pressedObj = null;
            }
            state.isPressed = false;
            state.eventData.dragging = false;
            state.eventData.pointerPress = null;
            state.eventData.rawPointerPress = null;
            states.Remove(pointerId);
        }

        public void ClearAll()
        {
            tempKeys.Clear();
            foreach (var k in states.Keys) tempKeys.Add(k);
            for (int i = 0; i < tempKeys.Count; i++)
                CancelPointer(tempKeys[i]);
        }

        private static GameObject ResolveHoverTarget(GameObject topHitGo)
        {
            if (topHitGo == null) return null;
            return ExecuteEvents.GetEventHandler<IPointerClickHandler>(topHitGo)
                ?? ExecuteEvents.GetEventHandler<IPointerEnterHandler>(topHitGo)
                ?? topHitGo;
        }

        private static void UpdateHover(PointerState state, GameObject newTarget)
        {
            if (newTarget == state.hoveredTarget) return;
            if (state.hoveredTarget != null)
                ExecuteEvents.ExecuteHierarchy(state.hoveredTarget, state.eventData, ExecuteEvents.pointerExitHandler);
            state.hoveredTarget = newTarget;
            if (state.hoveredTarget != null)
                ExecuteEvents.ExecuteHierarchy(state.hoveredTarget, state.eventData, ExecuteEvents.pointerEnterHandler);
        }

        private static void ClearHover(PointerState state)
        {
            if (state.hoveredTarget == null) return;
            ExecuteEvents.ExecuteHierarchy(state.hoveredTarget, state.eventData, ExecuteEvents.pointerExitHandler);
            state.hoveredTarget = null;
        }

        private static void ReleasePointer(PointerState state, GameObject topHitGo)
        {
            var ped = state.eventData;
            if (state.pressedObj != null)
            {
                ExecuteEvents.ExecuteHierarchy(state.pressedObj, ped, ExecuteEvents.pointerUpHandler);
                GameObject clickHandler = topHitGo != null ? ExecuteEvents.GetEventHandler<IPointerClickHandler>(topHitGo) : null;
                GameObject pressedClick = ExecuteEvents.GetEventHandler<IPointerClickHandler>(state.pressedObj);
                if (clickHandler != null && (pressedClick == null || clickHandler == pressedClick))
                    ExecuteEvents.Execute(clickHandler, ped, ExecuteEvents.pointerClickHandler);
            }
            else if (topHitGo != null)
            {
                ExecuteEvents.ExecuteHierarchy(topHitGo, ped, ExecuteEvents.pointerClickHandler);
            }

            state.pressedObj = null;
            state.isPressed = false;
            ped.dragging = false;
            ped.pointerPress = null;
            ped.rawPointerPress = null;
        }
    }
}
