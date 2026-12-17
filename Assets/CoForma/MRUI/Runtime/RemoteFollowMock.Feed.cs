using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    public sealed partial class RemoteFollowMock
    {
        const float FeedDistance = 5.5f;
        const string DesktopPointsKey = "CoForma.MockHeadset.Points.v1";
        const string PassthroughPointsKey = "CoForma.MockHeadset.PassthroughPoints.v1";

        [Serializable]
        sealed class FeedPoint
        {
            public string id;
            public string name;
            public string note, transcript;
            public Vector2 uv;
            public Vector3 position;
            public Quaternion rotation;
            public bool hasVoiceNote;
        }

        [Serializable]
        sealed class FeedPoints { public List<FeedPoint> points = new List<FeedPoint>(); }

        readonly Dictionary<WallPoint, FeedPoint> m_FeedMarkers = new Dictionary<WallPoint, FeedPoint>();
        FeedPoints m_FeedPoints;
        RectTransform m_FeedPlane;
        RawImage m_FeedImage;
        bool m_UsesPassthrough;
        float m_FeedTime;

        bool ShowFeed()
        {
            if (!m_FeedPlane)
            {
                m_UsesPassthrough = Application.isMobilePlatform || OVRManager.isHmdPresent;
                if (m_UsesPassthrough && !m_Session.passthrough) return false;
                var parent = m_UsesPassthrough ? (m_Session.rig ? m_Session.rig : m_Session.transform) : m_Session.eye.transform;
                m_FeedPlane = NewRect("Mock Site Points", parent);
                m_FeedPlane.gameObject.SetActive(false);
                if (!m_UsesPassthrough)
                {
                    m_FeedImage = BuildFeedCanvas(m_FeedPlane);
                    m_FeedImage.texture = m_DemoFrame;
                }

                m_FeedPoints = JsonUtility.FromJson<FeedPoints>(PlayerPrefs.GetString(PointsKey, "")) ?? new FeedPoints();
                foreach (var record in m_FeedPoints.points)
                {
                    var marker = m_UsesPassthrough
                        ? m_Points.SpawnMarker(m_FeedPlane.TransformPoint(record.position),
                            m_FeedPlane.rotation * record.rotation, record.name, false)
                        : m_Points.SpawnMarker(m_FeedPlane.position, m_FeedPlane.rotation, record.name, false);
                    RegisterFeedMarker(marker, record);
                }
            }

            m_FeedPlane.gameObject.SetActive(true);
            RefreshFeed(0f);
            return true;
        }

        void HideFeed()
        {
            if (!m_FeedPlane) return;
            m_FeedPlane.gameObject.SetActive(false);
        }

        RawImage BuildFeedCanvas(RectTransform plane)
        {
            plane.localPosition = Vector3.forward * FeedDistance;
            var canvas = plane.gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = m_Session.eye;
            canvas.sortingOrder = -10;
            var image = Frame("Headset Frames", plane).gameObject.AddComponent<RawImage>();
            image.raycastTarget = false;
            return image;
        }

        Vector2 FeedSize()
        {
            var projection = m_Session.eye.projectionMatrix;
            return new Vector2(2f * FeedDistance / Mathf.Abs(projection.m00), 2f * FeedDistance / Mathf.Abs(projection.m11)) * 1.005f;
        }

        void RefreshFeed(float dt)
        {
            if (m_UsesPassthrough || !m_FeedImage.texture) return;
            Vector2 size = FeedSize();
            if (m_FeedPlane.sizeDelta != size) m_FeedPlane.sizeDelta = size;

            Texture texture = m_FeedImage.texture;
            float ratio = (float)texture.width / texture.height / (size.x / size.y);
            Vector2 crop = ratio > 1f ? new Vector2(1f / ratio, 1f) : new Vector2(1f, ratio);
            m_FeedTime += dt;
            crop *= .94f;
            var offset = new Vector2(Mathf.Sin(m_FeedTime * .42f) * .018f, Mathf.Sin(m_FeedTime * .27f) * .012f);
            m_FeedImage.uvRect = new Rect((Vector2.one - crop) * .5f + offset, crop);

            PositionMarkers(size, m_FeedImage.uvRect);
        }

        void PositionMarkers(Vector2 size, Rect bounds)
        {
            foreach (var pair in m_FeedMarkers)
            {
                if (!pair.Key) continue;
                Vector2 uv = pair.Value.uv;
                var view = new Vector2((uv.x - bounds.x) / bounds.width, (uv.y - bounds.y) / bounds.height);
                pair.Key.transform.localPosition = new Vector3((view.x - .5f) * size.x, (view.y - .5f) * size.y, -.055f);
                bool visible = view.x >= 0f && view.x <= 1f && view.y >= 0f && view.y <= 1f;
                if (pair.Key.gameObject.activeSelf != visible) pair.Key.gameObject.SetActive(visible);
            }
        }

        WallPoint CreateFeedPreview(Ray ray)
        {
            if (m_UsesPassthrough)
            {
                var point = m_Points.PreviewPoint(ray, NextPointName(), useModel: false);
                if (!point) return null;
                RegisterFeedMarker(point, new FeedPoint
                {
                    id = Guid.NewGuid().ToString("N"),
                    name = point.pointName
                });
                return point;
            }

            if (!m_FeedImage.texture) return null;
            var viewPlane = new Plane(m_FeedPlane.forward, m_FeedPlane.position);
            if (!viewPlane.Raycast(ray, out float distance)) return null;
            Vector3 local = m_FeedPlane.InverseTransformPoint(ray.GetPoint(distance));
            var size = m_FeedPlane.rect.size;
            var view = new Vector2(local.x / size.x + .5f, local.y / size.y + .5f);
            if (view.x < 0f || view.x > 1f || view.y < 0f || view.y > 1f) return null;

            var crop = FeedCrop;
            var record = new FeedPoint
            {
                id = Guid.NewGuid().ToString("N"),
                name = NextPointName(),
                uv = crop.position + Vector2.Scale(view, crop.size)
            };
            var marker = m_Points.SpawnMarker(m_FeedPlane.position, m_FeedPlane.rotation, record.name, true);
            RegisterFeedMarker(marker, record);
            RefreshFeed(0f);
            return marker;
        }

        void RegisterFeedMarker(WallPoint marker, FeedPoint record)
        {
            marker.transform.SetParent(m_FeedPlane, true);
            if (m_UsesPassthrough)
            {
                record.position = marker.transform.localPosition;
                record.rotation = marker.transform.localRotation;
            }
            else
            {
                marker.transform.localRotation = Quaternion.identity;
                marker.transform.localScale = Vector3.one * (1.25f * FeedDistance / 2.8f);
            }
            marker.author = m_Points.author;
            marker.Clicked += ShowPointDetails;
            if (!Guid.TryParseExact(record.id, "N", out _)) record.id = marker.VoiceId;
            marker.VoiceId = record.id;
            marker.Transcript = record.transcript;
            if (record.note == LegacyDemoNote) record.note = "";
            record.hasVoiceNote = PointJournal.Takes(record.id).Count > 0;
            m_FeedMarkers.Add(marker, record);
        }

        string PointsKey => m_UsesPassthrough ? PassthroughPointsKey : DesktopPointsKey;

        void SaveFeedPoints()
        {
            PlayerPrefs.SetString(PointsKey, JsonUtility.ToJson(m_FeedPoints));
            PlayerPrefs.Save();
        }
    }
}
