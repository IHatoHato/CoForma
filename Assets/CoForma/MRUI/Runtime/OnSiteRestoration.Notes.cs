using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace CoForma.MRUI
{
    internal sealed partial class OnSiteRestoration
    {
        Text m_EmptyModel, m_PageLabel;
        RectTransform m_Actions, m_ViewButton, m_Recorder, m_PageControls;
        readonly RectTransform[] m_Rows = new RectTransform[3];
        readonly Text[] m_Dates = new Text[3], m_Transcripts = new Text[3], m_Play = new Text[3];
        List<string> m_Takes = new();
        readonly List<string> m_TextPages = new();
        int m_Index;
        bool m_ShowTakes, m_Editing;
        internal static bool EditingNote { get; private set; }
        RectTransform m_NoteEditor;
        Text m_DraftText;
        string m_Draft, m_IncludedTake;
        int m_Cursor;
        TouchScreenKeyboard m_NoteKeyboard;
#if ENABLE_INPUT_SYSTEM
        Keyboard m_PhysicalKeyboard;
#endif
        WallPoint SelectedMarker => m_Selected?.marker;

        void BuildNotes()
        {
            m_Notes = Panel("Point notes", m_PanelRoot, new Rect(57, -37, 671, 424),
                new Color32(238, 238, 238, 208), 36);
            m_NotesText = Label("Notes", m_Notes, new Rect(24, 21, 623, 288), "", 24, Color.black);
            m_NotesText.supportRichText = false;
            m_NoteEditor = Rect("Inline editor", m_Notes, new Rect(0, 0, 671, 424));
            var field = AddButton("Note field", m_NoteEditor, new Rect(16, 15, 639, 329), FocusNote);
            field.GetComponent<RayButton>().hoverScale = field.GetComponent<RayButton>().pressScale = 1;
            Shape("Paper", field, new Rect(0, 0, 639, 329), Color.white, 20);
            m_DraftText = Label("Draft", field, new Rect(14, 12, 611, 305), "", 24, Ink);
            m_DraftText.supportRichText = false;
            Button("Cancel", m_NoteEditor, new Rect(383, 358, 126, 48), Frost, Ink, CancelNote, 22);
            Button("Save", m_NoteEditor, new Rect(521, 358, 126, 48), new Color32(0, 116, 218, 255), Color.white, SaveNote, 22);
            m_NoteEditor.gameObject.SetActive(false);
            m_Actions = Rect("Point actions", m_Notes, new Rect(0, 364, 671, 42));
            Button("View 3D Model", m_Actions, new Rect(24, 0, 179, 42), Frost, Color.black,
                () => Open(Page.Versions), 21);
            m_ViewButton = Button("View Viewpoint", m_Actions, new Rect(213, 0, 183, 42), Frost, Color.black,
                OpenPhotoWindow, 21);
            var mic = VoiceButton("Voice recordings", m_Actions, new Rect(509, 0, 42, 42), Frost);
            mic.GetComponent<RayButton>().onClick.AddListener(() => ShowTakes(true));
            CenterGlyph(mic, "SearchField_Mic", 22, Color.black);
            var camera = IconButton("Capture viewpoint", 561, BeginCamera);
            CameraGlyph(camera, 21, 21, 1);
            var pen = IconButton("Edit note", 613, EditNote);
            var shaft = Shape("Pencil", pen, new Rect(11, 26, 23, 5), Ink, 1).rectTransform;
            shaft.localRotation = Quaternion.Euler(0, 0, 45);
            Shape("Tip", pen, new Rect(9, 29, 4, 4), Ink, 1);

            m_PageControls = Rect("Pages", m_Notes, new Rect(221, 311, 229, 42));
            Button("‹", m_PageControls, new Rect(0, 0, 42, 42), Frost, Ink, () => ChangePage(-1), 30);
            m_PageLabel = Label("Page", m_PageControls, new Rect(44, 0, 141, 42), "", 20, Ink, TextAnchor.MiddleCenter);
            Button("›", m_PageControls, new Rect(187, 0, 42, 42), Frost, Ink, () => ChangePage(1), 30);

            m_Recorder = Rect("Recording history", m_Notes, new Rect(0, 0, 671, 424));
            Label("Title", m_Recorder, new Rect(24, 11, 440, 45), "Voice recordings", 27, Ink, TextAnchor.MiddleLeft, true);
            for (int i = 0; i < m_Rows.Length; i++)
            {
                int row = i;
                var r = m_Rows[i] = Panel("Recording", m_Recorder, new Rect(24, 61 + i * 83, 623, 76), Frost, 19, false);
                m_Dates[i] = Label("Recorded", r, new Rect(16, 4, 466, 32), "", 20, SecondaryInk);
                m_Transcripts[i] = Label("Transcript", r, new Rect(16, 34, 470, 37), "", 22, Ink);
                m_Transcripts[i].supportRichText = false;
                m_Play[i] = Button("Play", r, new Rect(505, 14, 103, 48), Color.white, Ink, () =>
                {
                    int index = m_Index * 3 + row;
                    if (index < m_Takes.Count) m_Voice.ReplayVoice(m_Takes[index]);
                }, 22).GetComponentInChildren<Text>();
            }
            Button("Back", m_Recorder, new Rect(24, 364, 112, 42), Frost, Ink, () => ShowTakes(false), 22);
            var record = VoiceButton("Record", m_Recorder, new Rect(416, 358, 231, 50), Color.white);
            Label("Instruction", record, new Rect(0, 0, 231, 50), "Hold to record", 23,
                new Color32(197, 46, 46, 255), TextAnchor.MiddleCenter);
        }

        RectTransform VoiceButton(string name, Transform parent, Rect area, Color color)
        {
            var button = Rect(name, parent, area);
            AddHitbox(button);
            var control = button.gameObject.AddComponent<VoiceRecordButton>();
            control.target = () => SelectedMarker;
            control.recorder = m_Voice;
            Shape("Background", button, new Rect(Vector2.zero, area.size), color, area.height * .5f);
            return button;
        }

        RectTransform IconButton(string name, float x, Action action)
        {
            var button = AddButton(name, m_Actions, new Rect(x, 0, 42, 42), action);
            Shape("Background", button, new Rect(0, 0, 42, 42), Frost, 21);
            return button;
        }

        void CameraGlyph(Transform parent, float x, float y, float s)
        {
            Shape("Camera", parent, new Rect(x-12*s, y-7*s, 24*s, 17*s), Ink, 4*s);
            Shape("Top", parent, new Rect(x-6*s, y-10*s, 12*s, 6*s), Ink, 2*s);
            Shape("Lens", parent, new Rect(x-6*s, y-5*s, 12*s, 12*s), Color.white, 6*s);
            Shape("Glass", parent, new Rect(x-4*s, y-3*s, 8*s, 8*s), Ink, 4*s);
        }

        void ShowTakes(bool show)
        {
            if (!SelectedMarker) return;
            m_Voice.StopNotePlayback();
            m_ShowTakes = show;
            m_Index = 0;
            RefreshJournal();
        }

        internal void JournalChanged(WallPoint marker)
        {
            if (SelectedMarker != marker || !marker) return;
            RefreshJournal();
        }

        void UpdateJournal()
        {
            if (m_Page != Page.Notes || !SelectedMarker) return;
            if (!m_ShowTakes) return;
            for (int i = 0; i < 3 && m_Index * 3 + i < m_Takes.Count; i++)
                m_Play[i].text = m_Voice.IsPlaying(m_Takes[m_Index * 3 + i]) ? "Stop" : "Play";
        }

        const string DemoModelNote = "The damaged area is an irregular cavity, approximately 32 cm high and 18–25 cm wide, with a variable depth of 2–9 cm. For internal restoration, inject approximately 0.4 L of NHL 3.5 lime-based grout into identified cracks and voids extending 3–6 cm beneath the damaged surface. For external restoration, apply approximately 1.2 L of NHL 2 lime mortar mixed with limestone aggregates, following the cavity’s uneven contours with a variable thickness of 1–5 cm. Finally, reconstruct the missing fluted surface based on the adjacent intact column geometry, targeting a deviation below 3 mm.";

        string Note()
        {
            string original = m_Voice.ExistingNote(SelectedMarker);
            if (HasModel) original = DemoModelNote;
            else if (m_Selected.demoViewpoint) original = "Difficult to reach";
            string id = SelectedMarker.VoiceId;
            string body = PointJournal.Read(id, ".note", original ?? "");
            // An edited copy may already include the latest transcript. Keep raw versions unchanged.
            if (m_Takes.Count == 0) return body;
            string latest = m_Takes[0];
            if (PointJournal.Read(id, ".included") == latest) return body;
            string transcript = Transcript(latest);
            return string.IsNullOrWhiteSpace(transcript) ? body : (body + "\n\n" + transcript).Trim();
        }

        void EditNote()
        {
            if (!SelectedMarker || InputBlocked || m_Voice.Recording || ControllerRayPointer.ModalRoot) return;
            m_IncludedTake = m_Takes.Count > 0 && !string.IsNullOrEmpty(Transcript(m_Takes[0])) ? m_Takes[0] : "";
            m_Draft = Note();
            m_Cursor = m_Draft.Length;
            EditingNote = m_Editing = true;
            m_Actions.gameObject.SetActive(false);
            m_PageControls.gameObject.SetActive(false);
            m_NotesText.gameObject.SetActive(false);
            m_NoteEditor.gameObject.SetActive(true);
            ControllerRayPointer.ModalRoot = m_NoteEditor;
#if ENABLE_INPUT_SYSTEM
            m_PhysicalKeyboard = Keyboard.current;
            if (m_PhysicalKeyboard != null) m_PhysicalKeyboard.onTextInput += TypeNote;
#endif
            DrawDraft();
            OpenNoteKeyboard();
        }

        void OpenNoteKeyboard()
        {
            if (TouchScreenKeyboard.isSupported && m_NoteKeyboard == null)
                m_NoteKeyboard = TouchScreenKeyboard.Open(m_Draft, TouchScreenKeyboardType.Default, false, true);
        }

        int m_FirstVisible;
        void DrawDraft()
        {
            var display = m_Draft.Insert(m_Cursor, "|");
            var settings = m_DraftText.GetGenerationSettings(m_DraftText.rectTransform.rect.size);
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            var layout = m_DraftText.cachedTextGeneratorForLayout;
            layout.Populate(display, settings);
            var lines = layout.lines;
            int line = 0;
            while (line + 1 < lines.Count && lines[line + 1].startCharIdx <= m_Cursor) line++;
            // Scroll the text inside the card to keep the caret visible.
            int first = Mathf.Max(0, line - 7);
            m_FirstVisible = first == 0 ? 0 : lines[first].startCharIdx;
            m_DraftText.text = display.Substring(m_FirstVisible);
        }

        void FocusNote()
        {
            var gen = m_DraftText.cachedTextGenerator;
            var rect = m_DraftText.rectTransform;
            var ray = m_Pointer.CurrentRay;
            if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distanceToCard)) return;
            Vector2 hit = rect.InverseTransformPoint(ray.GetPoint(distanceToCard));
            hit *= m_DraftText.pixelsPerUnit;
            float best = float.PositiveInfinity;
            int index = m_Cursor;
            var characters = gen.characters;
            for (int i = 0; i < gen.characterCountVisible; i++)
            {
                var pos = characters[i].cursorPos;
                pos.y -= m_DraftText.fontSize * m_DraftText.pixelsPerUnit * .5f;
                float distance = (pos - hit).sqrMagnitude;
                if (distance >= best) continue;
                best = distance;
                index = m_FirstVisible + i;
                if (index > m_Cursor) index--;
            }
            m_Cursor = Mathf.Clamp(index, 0, m_Draft.Length);
            DrawDraft();
            OpenNoteKeyboard();
            if (m_NoteKeyboard != null && m_NoteKeyboard.canSetSelection)
                m_NoteKeyboard.selection = new RangeInt(m_Cursor, 0);
        }

        void UpdateNoteEditor()
        {
            if (OVRInput.GetDown(OVRInput.RawButton.B, OVRInput.Controller.RTouch))
            {
                CancelNote();
                return;
            }
            if (m_NoteKeyboard != null)
            {
                var text = m_NoteKeyboard.text;
                int cursor = m_NoteKeyboard.canGetSelection ? m_NoteKeyboard.selection.end : text.Length;
                if (text != m_Draft || cursor != m_Cursor)
                {
                    m_Draft = text;
                    m_Cursor = Mathf.Clamp(cursor, 0, text.Length);
                    DrawDraft();
                }
                if (m_NoteKeyboard.status != TouchScreenKeyboard.Status.Visible) m_NoteKeyboard = null;
                return;
            }
#if ENABLE_INPUT_SYSTEM
            var kb = m_PhysicalKeyboard;
            if (kb == null) return;
            if (kb.escapeKey.wasPressedThisFrame) { CancelNote(); return; }
            if (kb.enterKey.wasPressedThisFrame && kb.ctrlKey.isPressed) { SaveNote(); return; }
            if (kb.leftArrowKey.wasPressedThisFrame && m_Cursor > 0) m_Cursor--;
            else if (kb.rightArrowKey.wasPressedThisFrame && m_Cursor < m_Draft.Length) m_Cursor++;
            else if (kb.homeKey.wasPressedThisFrame) m_Cursor = 0;
            else if (kb.endKey.wasPressedThisFrame) m_Cursor = m_Draft.Length;
            else if (kb.backspaceKey.wasPressedThisFrame && m_Cursor > 0) m_Draft = m_Draft.Remove(--m_Cursor, 1);
            else if (kb.deleteKey.wasPressedThisFrame && m_Cursor < m_Draft.Length) m_Draft = m_Draft.Remove(m_Cursor, 1);
            else if (kb.enterKey.wasPressedThisFrame) InsertNote("\n");
            else if (kb.ctrlKey.isPressed && kb.vKey.wasPressedThisFrame) InsertNote(GUIUtility.systemCopyBuffer);
            else return;
            DrawDraft();
#endif
        }

#if ENABLE_INPUT_SYSTEM
        void TypeNote(char c)
        {
            if (m_NoteKeyboard != null || char.IsControl(c) || m_PhysicalKeyboard.ctrlKey.isPressed) return;
            InsertNote(c.ToString());
            DrawDraft();
        }

        void InsertNote(string text)
        {
            m_Draft = m_Draft.Insert(m_Cursor, text);
            m_Cursor += text.Length;
        }
#endif

        void SaveNote()
        {
            var marker = SelectedMarker;
            if (!m_Editing || !marker) return;
            try
            {
                string value = m_NoteKeyboard != null ? m_NoteKeyboard.text : m_Draft;
                PointJournal.WriteText(marker.VoiceId, ".note", value.Trim());
                PointJournal.WriteText(marker.VoiceId, ".included", m_IncludedTake);
                m_Voice.PersistIdentity(marker);
                m_Index = 0;
                EndNoteEdit();
                RefreshJournal();
            }
            catch (IOException e) { Debug.LogException(e); marker.VoiceFeedback("Could not save note."); }
        }

        void CancelNote()
        {
            EndNoteEdit();
            if (SelectedMarker) RefreshJournal();
        }

        void EndNoteEdit()
        {
            EditingNote = m_Editing = false;
            if (ControllerRayPointer.ModalRoot == m_NoteEditor) ControllerRayPointer.ModalRoot = null;
            if (m_NoteKeyboard != null) m_NoteKeyboard.active = false;
            m_NoteKeyboard = null;
#if ENABLE_INPUT_SYSTEM
            if (m_PhysicalKeyboard != null) m_PhysicalKeyboard.onTextInput -= TypeNote;
            m_PhysicalKeyboard = null;
#endif
            m_NoteEditor.gameObject.SetActive(false);
        }

        string Transcript(string take) => RemoteFollowMock.CleanTranscript(PointJournal.Read(take, ".txt",
            take == SelectedMarker.VoiceId ? SelectedMarker.Transcript ?? "" : ""));

        void RefreshJournal()
        {
            if (!SelectedMarker || m_Editing) return;
            var takes = PointJournal.Takes(SelectedMarker.VoiceId);
            if (takes.Count > m_Takes.Count) m_Index = 0;
            m_Takes = takes;
            m_Actions.gameObject.SetActive(!m_ShowTakes);
            m_ViewButton.gameObject.SetActive(HasViewpoint);
            m_Recorder.gameObject.SetActive(m_ShowTakes);
            m_NotesText.gameObject.SetActive(!m_ShowTakes || takes.Count == 0);
            m_NotesText.alignment = m_ShowTakes ? TextAnchor.MiddleCenter : TextAnchor.UpperLeft;
            m_TextPages.Clear();
            if (!m_ShowTakes)
            {
                string text = Note();
                Paginate(string.IsNullOrWhiteSpace(text) ? "No text available." : text);
            }
            else if (takes.Count == 0) m_NotesText.text = "No recordings yet.";
            ChangePage(0);
        }

        void Paginate(string text)
        {
            bool compact = text == DemoModelNote;
            m_NotesText.fontSize = compact ? 21 : 24;
            m_NotesText.lineSpacing = compact ? .92f : 1f;
            m_NotesText.rectTransform.sizeDelta = new Vector2(623, compact ? 333 : 288);
            var settings = m_NotesText.GetGenerationSettings(m_NotesText.rectTransform.rect.size);
            settings.verticalOverflow = VerticalWrapMode.Overflow;
            var generator = m_NotesText.cachedTextGeneratorForLayout;
            generator.Populate(text, settings);
            if (compact &&
                generator.GetPreferredHeight(text, settings) <= 333 * m_NotesText.pixelsPerUnit)
            {
                m_TextPages.Add(text);
                return;
            }
            int start = 0;
            for (int i = 7; i < generator.lineCount; i += 7)
            {
                int next = generator.lines[i].startCharIdx;
                if (next <= start || next >= text.Length) continue;
                m_TextPages.Add(text.Substring(start, next - start));
                start = next;
            }
            m_TextPages.Add(text.Substring(start));
        }

        void ChangePage(int delta)
        {
            int count = m_ShowTakes ? (m_Takes.Count + 2) / 3 : m_TextPages.Count;
            m_Index = Mathf.Clamp(m_Index + delta, 0, Mathf.Max(0, count - 1));
            m_PageControls.gameObject.SetActive(count > 1);
            m_PageLabel.text = $"{m_Index + 1} / {count}";
            if (!m_ShowTakes) { m_NotesText.text = m_TextPages[m_Index]; return; }
            for (int i = 0; i < 3; i++)
            {
                int index = m_Index * 3 + i;
                m_Rows[i].gameObject.SetActive(index < m_Takes.Count);
                if (index >= m_Takes.Count) continue;
                string id = m_Takes[index];
                DateTime time = File.GetLastWriteTime(PointJournal.PathFor(id, ".pcm"));
                m_Dates[i].text = $"V{m_Takes.Count-index}    {time:yyyy-MM-dd  HH:mm:ss}";
                string line = Transcript(id).Replace('\n',' ');
                m_Transcripts[i].text = line.Length == 0 ? "Audio recording" : line.Length > 20 ? line.Substring(0, 20) + "…" : line;
            }
        }
    }
}
