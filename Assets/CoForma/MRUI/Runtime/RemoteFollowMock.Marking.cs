using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        const int LiveVideoOrder = -100;
        enum MarkStep { Idle, Holding, WaitingForLock, Sending }
        MarkStep m_MarkStep;
        RectTransform m_MarkControls;
        Canvas m_LiveCanvas;
        Material m_LiveMaterial;
        RectTransform m_LiveCurtain;
        RawImage m_LiveImage;
        BoxCollider m_ImageHit;
        Text m_MarkHint;
        WallPoint m_AimPoint;
        // The project owns each marker and its journal. Only its presentation changes in Follow.
        readonly Dictionary<WallPoint, (Pose pose, BoxCollider hit, Canvas canvas, int order)> m_LivePins = new();
        readonly Dictionary<Graphic, Material> m_PinMaterials = new();
        float m_StepStart, m_HintUntil;
        float LiveHoldProgress => m_MarkStep == MarkStep.Holding
            ? Mathf.Clamp01((Time.unscaledTime - m_StepStart) / Mathf.Max(.1f, m_Points.placementHoldTime)) : 1f;

        void ShowLiveBackground(Texture frame)
        {
            if (!m_LiveCanvas)
            {
                var root = BuildMediaCanvas("Follow video", LiveVideoOrder, 2501, out m_LiveCanvas,
                    out m_LiveMaterial, out m_LiveCurtain, out m_LiveImage);
                BuildMarkControls(root);
                SetMediaMaterial(root, m_LiveMaterial);
            }
            var size = PlaceMedia(m_LiveImage, frame);
            m_ImageHit.size = new Vector3(size.x, size.y, 2f);
            m_MarkControls.localPosition = Vector3.down * (size.y * .5f + 64f);
            ControllerRayPointer.LiveView = this;
        }

        void HideLiveBackground()
        {
            if (ControllerRayPointer.LiveView == this) ControllerRayPointer.LiveView = null;
            m_LiveCanvas.gameObject.SetActive(false);
            m_LiveImage.texture = null;
            foreach (var pair in m_LivePins)
            {
                var point = pair.Key;
                if (!point) continue;
                var state = pair.Value;
                point.gameObject.SetActive(false);
                point.transform.SetPositionAndRotation(state.pose.position, state.pose.rotation);
                state.canvas.sortingOrder = state.order;
                state.canvas.enabled = state.hit.enabled = true;
            }
            m_LivePins.Clear();
            foreach (var pair in m_PinMaterials)
                if (pair.Key) pair.Key.material = pair.Value;
            m_PinMaterials.Clear();
        }

        internal bool IsLivePin(WallPoint point) => point && m_LivePins.ContainsKey(point);
        internal bool HitVideo(Ray ray, out RaycastHit hit, float distance) =>
            m_ImageHit.Raycast(ray, out hit, distance);

        void BuildMarkControls(Transform root)
        {
            var image = m_LiveImage.rectTransform;
            m_ImageHit = image.gameObject.AddComponent<BoxCollider>();
            m_ImageHit.isTrigger = true;
            // Keep the template's world-space canvas, scale and font resolution independent of the video canvas.
            m_AimPoint = CreateFollowPoint();
            m_MarkControls = NewRect("Follow instructions", root);
            m_MarkControls.sizeDelta = new Vector2(1900, 96);
            m_MarkHint = Label("Status", m_MarkControls, new Rect(0, 0, 1900, 96), "", 38,
                Color.white, TextAnchor.MiddleCenter);
        }

        WallPoint CreateFollowPoint()
        {
            var point = Instantiate(m_Points.markerTemplate).GetComponent<WallPoint>();
            point.GetComponent<BoxCollider>().enabled = false;
            var canvas = point.group.GetComponent<Canvas>();
            canvas.sortingOrder = LiveVideoOrder + 1;
            RaiseForeground(point.transform, restoreOnDock: false);
            return point;
        }

        void PositionFollowPoint(WallPoint point, Vector2 local)
        {
            var image = m_LiveImage.rectTransform;
            point.transform.SetPositionAndRotation(image.TransformPoint(local), image.rotation);
        }

        void EndLiveMark(string feedback = null)
        {
            if (m_LiveRoom && m_LiveRoom.VideoFeed) m_LiveRoom.VideoFeed.ClearMark();
            m_MarkStep = MarkStep.Idle;
            m_AimPoint.gameObject.SetActive(false);
            m_HintUntil = feedback == null ? 0 : Time.unscaledTime + 2f;
            m_MarkHint.text = feedback ?? "";
        }

        void UpdateLiveFollow()
        {
            var frame = LiveFrame;
            if (!frame) { StopFollowing(); return; }
            m_LiveImage.texture = frame;
            m_LiveImage.uvRect = m_LiveRoom.VideoFeed.DisplayRect(new Rect(0, 0, 1, 1));
            var eye = m_Session.eye.transform;
            m_LiveCurtain.SetPositionAndRotation(eye.position + eye.forward * .7f, eye.rotation);
            var feed = m_LiveRoom.VideoFeed;
            bool blocked = DevMenu.IsOpen || ControllerRayPointer.ModalRoot;
            m_MarkControls.gameObject.SetActive(!blocked && !Recording && !m_Points.RestorationFocused);
            UpdateLivePins(feed, !blocked && feed.CanMark);
            if (blocked)
            {
                if (m_MarkStep == MarkStep.Holding) EndLiveMark();
                return;
            }
            var pointer = m_Points.pointer;
            float now = Time.unscaledTime;
            var image = m_LiveImage.rectTransform;
            bool held = pointer && pointer.IsActive && pointer.SelectHeld;
            if (m_MarkStep != MarkStep.Idle && feed.MarkResult != null)
            {
                string result = feed.MarkResult;
                if (result.EndsWith(" shared", System.StringComparison.Ordinal))
                {
                    m_MarkedFeedbackUntil = now + MarkedFeedbackTime;
                    m_MarkIcon.text = "✓";
                    m_MarkTitle.text = result;
                    m_MarkInstruction.enabled = false;
                }
                EndLiveMark(result);
            }
            else if (m_MarkStep == MarkStep.Idle)
            {
                if (now >= m_HintUntil)
                    m_MarkHint.text = pointer && pointer.Hovered is WallPoint pin && IsLivePin(pin)
                        ? "Click to view · Hold to record"
                        : feed.CanMark ? "Hold the right trigger to mark" : "Waiting for on-site alignment";
                if (held && pointer.SelectPressedThisFrame && feed.CanMark && !Recording &&
                    !m_Points.RestorationFocused && !WallPointManager.InputBlocked &&
                    pointer.LiveHitCollider == m_ImageHit)
                {
                    // Sample the ray once. Subsequent head and hand movement cannot retarget the point.
                    Vector2 local = image.InverseTransformPoint(pointer.WorldTip);
                    feed.BeginMark(Rect.PointToNormalized(image.rect, local));
                    m_MarkStep = MarkStep.Holding;
                    m_StepStart = now;
                    m_MarkHint.text = "Locating point…";
                    PositionFollowPoint(m_AimPoint, local);
                    m_AimPoint.gameObject.SetActive(true);
                    m_AimPoint.Appear(true);
                }
            }
            else if (m_MarkStep == MarkStep.Holding && !held && LiveHoldProgress < 1f)
            {
                EndLiveMark();
            }
            else if (now - m_StepStart > 6f)
            {
                EndLiveMark(m_MarkStep == MarkStep.Sending
                    ? "No confirmation. Check shared points." : "Could not lock point. Try again.");
            }

            if (m_MarkStep is MarkStep.Holding or MarkStep.WaitingForLock)
            {
                float progress = LiveHoldProgress;
                m_AimPoint.ShowPlacementProgress(progress);
                if (progress >= 1f)
                {
                    m_MarkStep = MarkStep.WaitingForLock;
                    m_MarkHint.text = "Waiting for point confirmation…";
                }
                if (feed.LockedPosition is Vector3 position)
                {
                    bool inView = feed.ProjectPoint(position, out var uv);
                    m_AimPoint.gameObject.SetActive(inView);
                    if (inView) PositionFollowPoint(m_AimPoint, Rect.NormalizedToPoint(image.rect, uv));
                    m_MarkHint.text = inView ? "Point locked · Release to cancel" : "Point locked outside view · Keep holding";
                    if (m_MarkStep == MarkStep.WaitingForLock)
                    {
                        feed.ConfirmMark();
                        m_MarkStep = MarkStep.Sending;
                        m_StepStart = now;
                        m_AimPoint.gameObject.SetActive(false);
                        m_MarkHint.text = "Sharing point…";
                    }
                }
            }
        }

        void UpdateLivePins(OnSiteVideoFeed feed, bool visible)
        {
            var image = m_LiveImage.rectTransform;
            var points = m_Points.ChatPoints;
            for (int i = 0; i < points.Count; i++)
            {
                var point = points[i];
                if (!point || !m_Points.TryRoomPosition(point, out var local)) continue;
                Vector2 uv = default;
                bool inView = visible && feed.ProjectPoint(local, out uv);
                if (!m_LivePins.TryGetValue(point, out var state))
                {
                    if (!inView) continue;
                    var canvas = point.group.GetComponent<Canvas>();
                    state = (new Pose(point.transform.position, point.transform.rotation),
                        point.GetComponent<BoxCollider>(), canvas, canvas.sortingOrder);
                    m_LivePins.Add(point, state);
                    canvas.sortingOrder = LiveVideoOrder + 1;
                    RaiseForeground(point.transform, originals: m_PinMaterials);
                    point.gameObject.SetActive(true);
                }
                // Keep a held point alive when the camera turns away. Disabling the
                // GameObject would invoke WallPoint.OnCancel and discard its recording.
                if (state.hit.enabled != inView) state.hit.enabled = inView;
                if (state.canvas.enabled != inView) state.canvas.enabled = inView;
                if (inView) PositionFollowPoint(point, Rect.NormalizedToPoint(image.rect, uv));
            }
        }
    }
}
