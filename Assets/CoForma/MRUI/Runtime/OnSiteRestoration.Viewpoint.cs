using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Meta.XR;
using UnityEngine;
using UnityEngine.UI;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace CoForma.MRUI
{
    internal sealed partial class OnSiteRestoration
    {
        bool m_CameraOpen;
        RectTransform m_ViewCanvas, m_Shutter;
        readonly List<Canvas> m_Suspended = new();
#if UNITY_ANDROID && !UNITY_EDITOR
        PassthroughCameraAccess m_CaptureCamera;
#endif
        GameObject m_OwnCamera;
        Coroutine m_Capture;
        bool m_CameraReady;
        bool HasViewpoint => SelectedMarker && (m_Selected.demoViewpoint ||
            PointJournal.Photos(SelectedMarker.VoiceId).Count > 0);

        void BuildViewpoint()
        {
            m_ViewCanvas = CreateCanvas("Viewpoint", m_Root.transform, new Vector2(2992, 1684), 110);
            m_ViewCanvas.pivot = Vector2.one * .5f;
            var follow = m_ViewCanvas.gameObject.AddComponent<HeadLockedFollow>();
            follow.distance = 1.35f;
            follow.Snap();

            m_Shutter = AddButton("Take photo", m_ViewCanvas, new Rect(1424, 1360, 144, 144), TakePhoto);
            Shape("Shutter", m_Shutter, new Rect(0, 0, 144, 144), Color.white, 72);
            CameraGlyph(m_Shutter, 72, 72, 2.7f);

            foreach (var g in m_ViewCanvas.GetComponentsInChildren<Graphic>(true))
                g.material = g is FigmaRect ? m_InfoShapeMaterial : m_DimMaterial;
            m_ViewCanvas.gameObject.SetActive(false);
        }

        void OpenPhotoWindow()
        {
            if (SelectedMarker && !m_Voice.Recording &&
                m_Voice.OpenViewpoint(SelectedMarker, m_Selected.demoViewpoint && !m_Selected.useCapturedPhoto))
                ClosePoint();
        }

        void BeginCamera()
        {
            if (!SelectedMarker || m_Voice.Recording || m_CameraOpen) return;
            m_Voice.CloseViewpoint();
            m_Voice.StopNotePlayback();
            m_CameraOpen = true;
            m_Shutter.gameObject.SetActive(true);
            // Keep the scene live. Only the Follow image is part of the subject.
            foreach (Canvas canvas in FindObjectsByType<Canvas>())
            {
                if (!canvas.enabled || canvas == m_Voice.FeedCanvas) continue;
                m_Suspended.Add(canvas);
                canvas.enabled = false;
            }
            m_ViewCanvas.gameObject.SetActive(true);
            ControllerRayPointer.ModalRoot = m_ViewCanvas;
            FitShutter();
            PrepareCamera();
        }

        void FitShutter()
        {
            var projection = m_Session.eye.projectionMatrix;
            float width = 2.7f / Mathf.Abs(projection.m00);
            float height = 2.7f / Mathf.Abs(projection.m11);
            float scale = .90f * Mathf.Min(width / 2992, height / 1684);
            m_ViewCanvas.localScale = Vector3.one * scale;
        }

        void EndCamera()
        {
            if (!m_CameraOpen) return;
            m_CameraOpen = false;
            if (m_Capture != null) StopCoroutine(m_Capture);
            m_Capture = null;
            if (m_OwnCamera) Destroy(m_OwnCamera);
#if UNITY_ANDROID && !UNITY_EDITOR
            m_CaptureCamera = null;
#endif
            m_CameraReady = false;
            if (ControllerRayPointer.ModalRoot == m_ViewCanvas) ControllerRayPointer.ModalRoot = null;
            m_ViewCanvas.gameObject.SetActive(false);
            foreach (Canvas canvas in m_Suspended) if (canvas) canvas.enabled = true;
            m_Suspended.Clear();
            if (SelectedMarker) RefreshJournal();
        }

        void PrepareCamera()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!m_Voice.FeedTexture && !m_Session.InWim && !m_Session.VideoBackgroundActive)
            {
                const string permission = OVRPermissionsRequester.PassthroughCameraAccessPermission;
                if (!Permission.HasUserAuthorizedPermission(permission))
                {
                    var callbacks = new PermissionCallbacks();
                    callbacks.PermissionGranted += _ =>
                    {
                        if (this && m_CameraOpen) PrepareCamera();
                    };
                    callbacks.PermissionDenied += _ =>
                    {
                        if (this && m_CameraOpen) PhotoError("Camera permission denied.");
                    };
                    Permission.RequestUserPermission(permission, callbacks);
                    return;
                }
                if (!PassthroughCameraAccess.IsSupported) { PhotoError("Camera unavailable."); return; }
                m_CaptureCamera = FindAnyObjectByType<PassthroughCameraAccess>();
                if (!m_CaptureCamera)
                {
                    m_OwnCamera = new GameObject("Point photo camera");
                    m_OwnCamera.SetActive(false);
                    m_OwnCamera.transform.SetParent(m_Root.transform, false);
                    m_CaptureCamera = m_OwnCamera.AddComponent<PassthroughCameraAccess>();
                    m_CaptureCamera.CameraPosition = PassthroughCameraAccess.CameraPositionType.Left;
                    m_CaptureCamera.RequestedResolution = new Vector2Int(1280, 960);
                    m_OwnCamera.SetActive(true);
                }
            }
#endif
            m_CameraReady = true;
        }

        void PhotoError(string message)
        {
            EndCamera();
            if (SelectedMarker) SelectedMarker.VoiceFeedback(message);
        }

        void TakePhoto()
        {
            if (m_CameraReady && m_Capture == null) m_Capture = StartCoroutine(CapturePhoto());
        }

        IEnumerator CapturePhoto()
        {
            m_Shutter.gameObject.SetActive(false);
            yield return null;
            Texture frame = m_Voice.FeedTexture;
            Rect crop = frame ? m_Voice.FeedCrop : new Rect(0, 0, 1, 1);
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!m_Voice.FeedTexture && !m_Session.InWim && !m_Session.VideoBackgroundActive)
            {
                float deadline = Time.realtimeSinceStartup + 8;
                while (m_CaptureCamera && Time.realtimeSinceStartup < deadline)
                {
                    if (m_CaptureCamera.IsPlaying && m_CaptureCamera.IsUpdatedThisFrame)
                    {
                        frame = m_CaptureCamera.GetTexture();
                        if (frame) break;
                    }
                    yield return null;
                }
                if (!frame) { m_Capture = null; PhotoError("No camera frame. Try again."); yield break; }
            }
#endif
            m_Capture = null;
            try
            {
                byte[] jpeg = CaptureJpeg(frame, crop);
                PointJournal.Write(PointJournal.NewTake(SelectedMarker.VoiceId), ".jpg", jpeg);
                if (m_Selected.demoViewpoint) m_Selected.useCapturedPhoto = true;
                m_Voice.PersistIdentity(SelectedMarker);
                EndCamera();
                SelectedMarker.Pulse();
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                PhotoError("Could not save viewpoint.");
            }
        }

        byte[] CaptureJpeg(Texture frame, Rect crop)
        {
            int width = frame ? frame.width : 1600;
            int height = frame ? frame.height : Mathf.RoundToInt(width / m_Session.eye.aspect);
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            Texture2D photo = null;
            GameObject cameraObject = null;
            try
            {
                if (frame) Graphics.Blit(frame, target, crop.size, crop.position);
                else
                {
                    cameraObject = new GameObject("Viewpoint render");
                    var cam = cameraObject.AddComponent<Camera>();
                    cam.enabled = false;
                    cam.CopyFrom(m_Session.eye);
                    cam.enabled = false;
                    cam.stereoTargetEye = StereoTargetEyeMask.None;
                    cam.transform.SetPositionAndRotation(m_Session.eye.transform.position, m_Session.eye.transform.rotation);
                    cam.cullingMask &= ~(1 << 5);
                    cam.targetTexture = target;
                    cam.Render();
                    cam.targetTexture = null;
                }
                RenderTexture.active = target;
                photo = new Texture2D(width, height, TextureFormat.RGB24, false);
                photo.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                photo.Apply();
                var bytes = photo.EncodeToJPG(92);
                if (bytes == null || bytes.Length == 0) throw new IOException("Empty image");
                return bytes;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                if (cameraObject) Destroy(cameraObject);
                if (photo) Destroy(photo);
            }
        }
    }
}
