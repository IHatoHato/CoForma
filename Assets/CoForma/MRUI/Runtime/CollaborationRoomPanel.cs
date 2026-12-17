using System;
using UnityEngine;
using UnityEngine.UI;

namespace CoForma.MRUI
{
    // A controller-ray keyboard keeps the join flow inside the headset.
    sealed class CollaborationRoomPanel
    {
        const string Characters = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789";
        const int MaxCodeLength = 12;
        readonly CollaborationRoom m_Room;
        readonly Camera m_Eye;
        GameObject m_Root, m_Keyboard, m_Main, m_Quality;
        RayButton m_Settings;
        Text m_Resolution, m_Fps, m_Bitrate, m_CaptureStats, m_StreamStats, m_CurrentStats;
        readonly RayButton[] m_Presets = new RayButton[OnSiteVideoFeed.Presets.Length];
        static readonly int[] Rates = { 6, 10, 12, 16, 20 };
        OnSiteVideoFeed.Quality m_Draft;
        bool m_Editing;
        Font m_Font;
        Text m_Status, m_Code, m_ShareLabel, m_ModeLabel;
        RayButton m_Mic, m_Resume;
        Text m_MicText;
        Text m_LocalHands, m_PeerHands;
        float m_NextHandRefresh;
        bool m_HasProject;
        bool m_WasIdle;
        RayButton m_Create, m_EnterCode, m_Join, m_Leave, m_Share, m_Mode;
        bool m_EnteringCode;
        string m_Input = "";

        public CollaborationRoomPanel(CollaborationRoom room, Camera eye)
        {
            m_Room = room;
            m_Eye = eye;
        }

        public void Open()
        {
            if (!m_Eye) return;
            if (!m_Root) Build();
            m_HasProject = WallPointManager.HasProject;
            m_Editing = false;
            DevMenu.Instance.Close();
            var eye = m_Eye.transform;
            Vector3 forward = Vector3.ProjectOnPlane(eye.forward, Vector3.up).normalized;
            if (forward == Vector3.zero) forward = Vector3.forward;
            m_Root.transform.SetPositionAndRotation(eye.position + forward * 0.85f - Vector3.up * 0.07f,
                Quaternion.LookRotation(forward));
            m_Root.SetActive(true);
            Refresh();
        }

        void Close() => m_Root.SetActive(false);

        public void Refresh()
        {
            if (!m_Root || !m_Root.activeSelf) return;
            if (DevMenu.IsOpen)
            {
                Close();
                return;
            }
            bool idle = !m_Room.Busy && !m_Room.InRoom;
            if (idle && !m_WasIdle) m_HasProject = WallPointManager.HasProject;
            m_WasIdle = idle;
            bool entering = idle && m_EnteringCode;
            m_Create.gameObject.SetActive(idle && !entering);
            m_Resume.gameObject.SetActive(idle && !entering && m_HasProject);
            m_Resume.interactable = m_Room.CanConnect;
            m_Mic.gameObject.SetActive(m_Room.Comms.Connected);
            if (!m_Room.Comms.Connected)
            {
                SetText(m_LocalHands, "");
                SetText(m_PeerHands, "");
                m_NextHandRefresh = 0;
            }
            else if (Time.unscaledTime >= m_NextHandRefresh)
            {
                m_NextHandRefresh = Time.unscaledTime + .2f;
                SetText(m_LocalHands, "本机发送\n" + m_Room.LocalHands);
                SetText(m_PeerHands, "对方传入\n" + m_Room.PeerHands);
            }
            SetText(m_MicText, m_Room.Comms.Caption);
            m_EnterCode.gameObject.SetActive(idle && !entering);
            m_Keyboard.SetActive(entering);
            m_Leave.gameObject.SetActive(!idle);
            var feed = m_Room.VideoFeed;
            bool canShare = feed && feed.CanShare;
            if (!canShare || !feed.CanConfigure || feed.Resolutions.Length == 0) m_Editing = false;
            m_Main.SetActive(!m_Editing);
            m_Quality.SetActive(m_Editing);
            if (m_Editing)
            {
                SetText(m_CaptureStats, feed.CaptureInfo.Length > 0 ? feed.CaptureInfo : feed.Status);
                SetText(m_StreamStats, feed.VideoStats.Length > 0 ? feed.VideoStats : "接通视频后显示实际编码数据");
                return;
            }
            m_Settings.gameObject.SetActive(canShare && feed.CanConfigure && feed.Resolutions.Length > 0);
            SetText(m_CurrentStats, feed && feed.Sharing ? feed.VideoStats : "");
            m_Share.gameObject.SetActive(canShare);
            m_Mode.gameObject.SetActive(canShare);
            if (canShare) SetText(m_ModeLabel, feed.RoomOnly ? "仅房间中继" : "自动切换高清");
            if (canShare) SetText(m_ShareLabel, feed.Sharing ? "停止共享视角" : "共享现场视角");
            m_Create.interactable = m_Room.CanConnect;
            m_EnterCode.interactable = m_Room.CanConnect;
            m_Join.interactable = m_Room.CanConnect && m_Input.Length > 0;
            SetText(m_Status, canShare && (feed.Sharing || feed.ShareFailed) ? feed.Status : m_Room.Status);
            SetText(m_Code, m_Room.JoinCode != null ? "加入码  " + m_Room.JoinCode + (m_Room.Transferring ? "   ·   资料同步中" : "") :
                entering ? (m_Input.Length == 0 ? "输入加入码" : m_Input) : "");
        }

        static void SetText(Text label, string value)
        {
            if (label.text != value) label.text = value;
        }

        void Build()
        {
            var template = DevMenu.Instance.rowTemplate.GetComponentInChildren<Text>(true);
            m_Font = template ? template.font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var root = CreateRect("Multiplayer Room", null, Vector2.zero, new Vector2(740f, 530f));
            m_Root = root.gameObject;
            root.localScale = Vector3.one * 0.001f;
            var canvas = m_Root.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            canvas.worldCamera = m_Eye;
            var background = m_Root.AddWorldGraphic<Image>();
            background.color = new Color(0.055f, 0.077f, 0.11f, 0.98f);
            background.raycastTarget = false;

            var page = CreateRect("Room controls", root, Vector2.zero, root.sizeDelta);
            m_Main = page.gameObject;
            BuildQuality(root);
            root = page;
            Label(root, "多人联机", 0f, 210f, 520f, 52f, 38);
            Button(root, "×", 311f, 210f, 64f, 52f, Close);
            m_Status = Label(root, "", 0f, 152f, 700f, 48f, 28);
            m_Code = Label(root, "", 0f, 97f, 700f, 53f, 37);
            m_Create = Button(root, "创建房间", -151f, -4f, 264f, 74f, () => m_Room.Connect(true));
            m_EnterCode = Button(root, "输入加入码", 151f, -4f, 264f, 74f, () => m_EnteringCode = true);
            m_CurrentStats = Label(root, "", 0f, 48f, 710f, 38f, 22);
            m_Leave = Button(root, "取消 / 离开", 0f, -196f, 264f, 60f, m_Room.Leave);
            m_LocalHands = Label(root, "", -249f, -196f, 206f, 76f, 22);
            m_PeerHands = Label(root, "", 249f, -196f, 206f, 76f, 22);
            m_Resume = Button(root, "继续上次项目并开房", 0f, -105f, 480f, 64f, () => m_Room.Connect(true, resume:true));
            m_Mic = Button(root, "开启麦克风", 158f, -15f, 288f, 64f, () => m_Room.Comms.Toggle());
            m_MicText = m_Mic.GetComponentInChildren<Text>();
            m_Share = Button(root, "共享现场视角", -158f, -15f, 288f, 64f, () => m_Room.VideoFeed.ToggleShare());
            m_ShareLabel = m_Share.GetComponentInChildren<Text>();
            m_Mode = Button(root, "自动切换高清", -158f, -105f, 288f, 64f, () => m_Room.VideoFeed.ToggleRoomOnly());
            m_ModeLabel = m_Mode.GetComponentInChildren<Text>();
            m_Settings = Button(root, "画质设置", 158f, -105f, 288f, 64f, () =>
            {
                m_Editing = true;
                m_Quality.SetActive(true);
                SelectQuality(m_Room.VideoFeed.Selected);
            });

            var keyboard = CreateRect("Join Code Keyboard", root, Vector2.zero, root.sizeDelta);
            m_Keyboard = keyboard.gameObject;
            for (int i = 0; i < Characters.Length; i++)
            {
                char key = Characters[i];
                Button(keyboard, key.ToString(), (i % 9 - 4) * 73f, 40f - (i / 9) * 55f, 65f, 47f,
                    () => { if (m_Input.Length < MaxCodeLength) m_Input += key; });
            }
            Button(keyboard, "返回", -236f, -200f, 166f, 56f, () => m_EnteringCode = false);
            Button(keyboard, "退格", 0f, -200f, 166f, 56f,
                () => { if (m_Input.Length > 0) m_Input = m_Input.Substring(0, m_Input.Length - 1); });
            m_Join = Button(keyboard, "加入房间", 236f, -200f, 186f, 56f, () => m_Room.Connect(false, m_Input));
        }

        void BuildQuality(RectTransform root)
        {
            var page = CreateRect("Video quality", root, Vector2.zero, root.sizeDelta);
            m_Quality = page.gameObject;
            Label(page, "现场视频画质", 0, 216, 650, 50, 36);
            Label(page, "选择预设，或点击下方数值切换参数", 0, 165, 700, 36, 24);
            string[] names = { "标准", "高清", "流畅", "超清方形", "超清横屏" };
            for (int i = 0; i < names.Length; ++i)
            {
                int index = i;
                m_Presets[i] = Button(page, names[i], -276 + i * 138, 108, 128, 58,
                    () => SelectQuality(OnSiteVideoFeed.Presets[index]));
                m_Presets[i].GetComponentInChildren<Text>().fontSize = 26;
            }
            Label(page, "输出分辨率", -208, 48, 240, 32, 22);
            Label(page, "帧率上限", 23, 48, 180, 32, 22);
            Label(page, "码率上限", 227, 48, 198, 32, 22);
            m_Resolution = Button(page, "", -208, -4, 244, 60, () =>
            {
                var sizes = m_Room.VideoFeed.Resolutions;
                var size = sizes[(Array.IndexOf(sizes, m_Draft.Size) + 1) % sizes.Length];
                SelectQuality(new OnSiteVideoFeed.Quality(size, m_Draft.Fps, m_Draft.Mbps));
            }).GetComponentInChildren<Text>();
            m_Fps = Button(page, "", 23, -4, 174, 60, () =>
                SelectQuality(new OnSiteVideoFeed.Quality(m_Draft.Size, m_Draft.Fps == 30 ? 60 : 30, m_Draft.Mbps)))
                .GetComponentInChildren<Text>();
            m_Bitrate = Button(page, "", 227, -4, 204, 60, () =>
                SelectQuality(new OnSiteVideoFeed.Quality(m_Draft.Size, m_Draft.Fps,
                    Rates[(Array.IndexOf(Rates, m_Draft.Mbps) + 1) % Rates.Length]))).GetComponentInChildren<Text>();
            m_CaptureStats = Label(page, "", 0, -71, 704, 38, 24);
            m_StreamStats = Label(page, "", 0, -113, 704, 38, 22);
            Button(page, "返回", -154, -192, 272, 64, () => m_Editing = false);
            Button(page, "应用画质", 154, -192, 272, 64, () =>
            {
                m_Editing = false;
                m_Room.VideoFeed.ApplyQuality(m_Draft);
            });
            m_Quality.SetActive(false);
        }

        void SelectQuality(OnSiteVideoFeed.Quality choice)
        {
            m_Draft = choice;
            for (int i = 0; i < m_Presets.Length; ++i)
            {
                var preset = OnSiteVideoFeed.Presets[i];
                var button = m_Presets[i];
                bool available = m_Room.VideoFeed.Supports(preset.Size);
                bool selected = choice.Size == preset.Size && choice.Fps == preset.Fps && choice.Mbps == preset.Mbps;
                button.interactable = available;
                button.GetComponent<Image>().color = !available ? new Color(.12f, .14f, .17f) :
                    selected ? new Color(.03f, .48f, .44f) : new Color(.185f, .30f, .46f);
                button.GetComponentInChildren<Text>(true).color = available ? Color.white : Color.gray;
            }
            SetText(m_Resolution, $"{choice.Size.x}×{choice.Size.y}");
            SetText(m_Fps, $"{choice.Fps} FPS");
            bool adjustable = choice.CanUse60;
            m_Fps.GetComponentInParent<RayButton>().interactable = adjustable;
            m_Fps.color = adjustable ? Color.white : Color.gray;
            SetText(m_Bitrate, $"{choice.Mbps} Mbps");
        }

        Text Label(Transform parent, string value, float x, float y, float width, float height, int size)
        {
            var rect = CreateRect("Label", parent, new Vector2(x, y), new Vector2(width, height));
            var text = rect.gameObject.AddWorldGraphic<Text>();
            text.font = m_Font;
            text.text = value;
            text.fontSize = size;
            text.alignment = TextAnchor.MiddleCenter;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }

        RayButton Button(Transform parent, string value, float x, float y, float width, float height, Action click)
        {
            var rect = CreateRect(value, parent, new Vector2(x, y), new Vector2(width, height));
            var fill = rect.gameObject.AddWorldGraphic<Image>();
            fill.color = new Color(0.185f, 0.30f, 0.46f);
            fill.raycastTarget = false;
            Label(rect, value, 0f, 0f, width, height, 30);
            var collider = rect.gameObject.AddComponent<BoxCollider>();
            collider.isTrigger = true;
            collider.size = new Vector3(width, height, 18f);
            var button = rect.gameObject.AddComponent<RayButton>();
            button.onClick.AddListener(() => { click(); Refresh(); });
            return button;
        }

        static RectTransform CreateRect(string name, Transform parent, Vector2 position, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = 5 };
            var rect = (RectTransform)go.transform;
            rect.SetParent(parent, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            return rect;
        }

        public void Dispose()
        {
            if (m_Root) UnityEngine.Object.Destroy(m_Root);
        }
    }
}
