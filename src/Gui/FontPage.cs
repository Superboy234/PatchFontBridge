using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace WinmmProxyMaker {
/// <summary>Font replacement, menu hotkey and a preview. Nothing is written until an installation or "apply".</summary>
sealed class FontPage : Page {
    static string[] installedFonts;

    readonly Banner source;
    readonly CheckOption replaceFont, bold;
    readonly FlatCombo face, charset;
    readonly List<int> charsets = new List<int> { -1, 136, 134, 128, 129 };
    readonly NumberBox height, width, spacing;
    readonly HotkeyBox hotkey;
    readonly TextBlock faceHint, hotkeyHint;
    readonly FontPreview preview;
    readonly TextBlock previewHint;
    readonly TextBox sample;
    readonly ActionButton apply, distribute;
    int vk, modifiers;
    string hotkeyProblem;
    bool rendering;

    public FontPage(UiContext ui, MainForm main) : base(ui, main, "font") {
        source = Content.Add(new Banner(ui));

        Box font = Content.Add(Box.NewCard(ui, 10));
        replaceFont = font.Add(new CheckOption(ui, L.T("用下面的字型取代遊戲字型", "Replace the game's font with the one below"),
            L.T("不勾選就保留漢化補丁自己的字型。有些補丁用特殊字元對應，換字型後可能出現錯字。", "Leave this off to keep the patch's own font. Some patches map characters in a special way, and another font may then show wrong characters.")) { Name = "replaceFont" });
        face = new FlatCombo(ui, true) { Name = "face", AccessibleName = L.T("字型", "Font"), AutoCompleteMode = AutoCompleteMode.Append, AutoCompleteSource = AutoCompleteSource.ListItems, DropDownHeight = ui.S(320) };
        face.Items.AddRange(InstalledFonts());
        AddRow(font, L.T("字型", "Font"), face, null);
        faceHint = AddBelow(font, TextBlock.Hint(ui, ""));

        height = new NumberBox(ui, 50, 200) { Name = "height" };
        width = new NumberBox(ui, 50, 200) { Name = "width" };
        spacing = new NumberBox(ui, FontPreset.MinSpacing, FontPreset.MaxSpacing) { Name = "spacing" };
        Box metrics = Box.Row(ui, 12);
        AddMetric(metrics, L.T("高度 %", "Height %"), height);
        AddMetric(metrics, L.T("寬度 %", "Width %"), width);
        AddMetric(metrics, L.T("字距（像素）", "Spacing (px)"), spacing);
        AddRow(font, L.T("大小", "Size"), metrics, null);
        bold = AddBelow(font, new CheckOption(ui, L.T("粗體", "Bold"), "") { Name = "bold" });
        charset = new FlatCombo(ui, false) { Name = "charset", AccessibleName = L.T("字集", "Character set") };
        charset.Items.AddRange(charsets.Select(c => (object)FontPreset.CharsetName(c)).ToArray());
        AddRow(font, L.T("字集", "Character set"), charset, null);

        Box sampleCard = Content.Add(Box.NewCard(ui, 10));
        sampleCard.Add(TextBlock.Heading(ui, L.T("預覽", "Preview")));
        preview = sampleCard.Add(new FontPreview(ui));
        previewHint = sampleCard.Add(TextBlock.Hint(ui, ""));
        sample = new TextBox { Name = "sample", Multiline = true, BorderStyle = BorderStyle.None, AcceptsReturn = true, AccessibleName = L.T("預覽文字", "Preview text"), Text = main.SampleText };
        AddRow(sampleCard, L.T("預覽文字", "Sample text"), new Field(ui, sample, 74), null).AlignTop = true;

        Box keys = Content.Add(Box.NewCard(ui, 10));
        hotkey = new HotkeyBox(ui) { Name = "hotkey" };
        AddRow(keys, L.T("選單快捷鍵", "Menu hotkey"), hotkey, null);
        hotkeyHint = AddBelow(keys, TextBlock.Hint(ui, ""));

        BarText.Set("", Tone.Neutral);
        distribute = Bar.Add(new ActionButton(ui, L.T("套用到其他遊戲…", "Apply to other games…"), ButtonKind.Secondary) { Name = "distribute" });
        apply = Bar.Add(new ActionButton(ui, L.T("套用到這個遊戲", "Apply to this game"), ButtonKind.Primary) { Name = "apply" });
        distribute.Click += delegate { main.Distribute(); };
        apply.Click += delegate { main.ApplyPreset(); };

        replaceFont.CheckedChanged += Edited;
        face.TextChanged += Edited;
        height.ValueChanged += Edited;
        width.ValueChanged += Edited;
        spacing.ValueChanged += Edited;
        bold.CheckedChanged += Edited;
        charset.SelectedIndexChanged += Edited;
        hotkey.Recorded += delegate(int key, int mask) { vk = key; modifiers = mask; hotkeyProblem = null; Edited(hotkey, EventArgs.Empty); };
        hotkey.Refused += delegate(string reason) { hotkeyProblem = reason; Main.RenderPages(); };
        sample.TextChanged += delegate { main.SampleText = sample.Text; if (!rendering) Main.RenderPages(); };
    }

    void AddMetric(Box parent, string label, NumberBox box) {
        Box column = parent.Add(Box.Column(Ui, 4), Box.Fill);
        column.Add(TextBlock.Hint(Ui, label));
        column.Add(new Field(Ui, box));
        box.AccessibleName = label;
    }

    static object[] InstalledFonts() {
        if (installedFonts == null)
            using (var fonts = new InstalledFontCollection()) installedFonts = fonts.Families.Select(f => f.Name).Where(n => n.Length > 0).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToArray();
        return installedFonts;
    }

    static bool FontExists(string name) {
        try { using (new FontFamily(name)) return true; }
        catch (ArgumentException) { return false; }
    }

    void Edited(object sender, EventArgs e) {
        if (rendering) return;
        Main.EditPreset(new FontPreset {
            OverrideFont = replaceFont.Checked, Face = face.Text.Trim(), Height = (int)height.Value, Width = (int)width.Value, Spacing = (int)spacing.Value,
            Bold = bold.Checked, Charset = charsets[Math.Max(0, charset.SelectedIndex)], Vk = vk, Modifiers = modifiers
        });
    }

    protected override void RenderPage(GameSession s) {
        rendering = true;
        try {
            FontPreset p = s.Preset;
            replaceFont.Checked = p.OverrideFont;
            // While typing, the text may only differ by a trailing space.
            if (face.Text.Trim() != p.Face) face.Text = p.Face;
            height.Value = p.Height;
            width.Value = p.Width;
            spacing.Value = p.Spacing;
            bold.Checked = p.Bold;
            if (!charsets.Contains(p.Charset)) {
                charsets.Add(p.Charset);
                charset.Items.Add(FontPreset.CharsetName(p.Charset));
            }
            charset.SelectedIndex = charsets.IndexOf(p.Charset);
            vk = p.Vk;
            modifiers = p.Modifiers;
            hotkey.ShowKeys(p.HotkeyText());

            bool idle = !Main.Busy, fontOptions = idle && p.OverrideFont;
            replaceFont.Enabled = hotkey.Enabled = idle;
            foreach (Control c in new Control[] { face, height, width, spacing, bold, charset }) c.Enabled = fontOptions;

            source.Set(DescribeSource(s));
            bool missing = p.OverrideFont && p.Face.Length > 0 && !FontExists(p.Face);
            string problem = s.PresetProblem;
            faceHint.Set(problem ?? (missing ? L.T("這台電腦沒有這個字型，遊戲會改用別的字型。", "This font is not installed here; the game will use another one.")
                : p.OverrideFont && p.Face.Length == 0 ? L.T("沒有選字型：遊戲保留原本的字型，只套用下面的大小與樣式。", "No font chosen: the game keeps its own font and only the size and style below apply.") : ""), problem != null ? Tone.Error : missing ? Tone.Warning : Tone.Neutral);
            ((Box)faceHint.Parent.Parent).Show(faceHint.Parent, faceHint.Text.Length > 0);

            preview.Set(p, Main.SampleText);
            previewHint.Set(p.OverrideFont
                ? L.T("用這台電腦的字型繪製。遊戲引擎的描邊和文字編碼仍可能不同。", "Drawn with the fonts on this computer. Outlines and text encoding in the game may differ.")
                : L.T("目前不會替換字型，遊戲會用漢化補丁自己的字型；這裡只是讓你先比較。", "The font is not replaced at the moment; the game uses the patch's own font. This is only for comparison."), Tone.Neutral);
            hotkeyHint.Set(hotkeyProblem ?? DescribeHotkey(s), hotkeyProblem != null ? Tone.Error : Tone.Neutral);

            apply.Enabled = idle && s.IsSettled && s.Install.Loaded && problem == null;
            distribute.Enabled = idle && problem == null && Main.RecentGames.Count > 0;
            BarText.Set(DescribeApply(s), Tone.Neutral);
        }
        finally { rendering = false; }
    }

    BannerContent DescribeSource(GameSession s) {
        BannerContent c;
        switch (s.PresetOrigin) {
            case PresetOrigin.Game:
                c = new BannerContent(Tone.Info, L.T("這是「" + Main.GameName + "」目前的設定", "Current settings of “" + Main.GameName + "”"), L.T("從已安裝的遊戲讀取。修改後要按「套用到這個遊戲」才會寫入。", "Read from the installed game. Changes are written when you choose “Apply to this game”."));
                break;
            case PresetOrigin.ExistingIni:
                c = new BannerContent(Tone.Info, L.T("讀自遊戲資料夾現有的 FontHook.ini", "Read from the FontHook.ini already in the game folder"), L.T("安裝時會沿用其中的其他設定，並先備份原檔。", "Installing keeps its other settings and backs up the file first."));
                break;
            case PresetOrigin.User:
                if (s.Preset.Fields != FontFields.All) {
                    string names = FontPreset.NamesOf(s.Preset.Fields);
                    return new BannerContent(Tone.Info, L.T("你編輯的設定，還沒寫入任何檔案", "Your edited settings, not written to any file yet"), L.T("會改變：" + names + "。其他設定維持遊戲目前的內容。", "This changes: " + names + ". Every other setting stays as it is in the game. ")
                        + (s.Install.Installed ? L.T("按「套用到這個遊戲」寫入。", "Choose “Apply to this game” to write them.") : L.T("安裝時會一起寫入。", "They are written during the installation.")));
                }
                return new BannerContent(Tone.Info, L.T("你編輯的設定，還沒寫入任何檔案", "Your edited settings, not written to any file yet"), s.Install.Installed ? L.T("按「套用到這個遊戲」寫入。", "Choose “Apply to this game” to write them.") : L.T("安裝時會一起寫入。換到其他還沒安裝的遊戲時也會保留。", "They are written during the installation, and kept when you switch to another game that is not installed yet."));
            default:
                return new BannerContent(Tone.Info, L.T("預設值", "Default settings"), s.Install.Installed ? L.T("這個遊戲沒有自己的字型設定。按「套用到這個遊戲」就會寫入下面的設定。", "This game has no font settings of its own. “Apply to this game” writes the settings below.") : L.T("不修改也可以直接安裝。", "You can install without changing anything here."));
        }
        return s.HasOtherDraft ? c.Offer(L.T("改用我剛才編輯的設定", "Use the settings I edited earlier"), Main.UseDraft) : c;
    }

    static string DescribeHotkey(GameSession s) {
        if (s.RegisteredHotkey != null) return L.T("上次啟動時實際註冊的是 " + s.RegisteredHotkey + "。修改後下次啟動生效。", "The last run registered " + s.RegisteredHotkey + ". Changes apply the next time the game starts.");
        return L.T("在遊戲中按這組快捷鍵開啟 SimpleFontHook 選單。如果被其他程式占用，會依序改用 Insert、Pause、Scroll Lock。", "Opens the SimpleFontHook menu in the game. If another program already uses it, Insert, Pause and Scroll Lock are tried in turn.");
    }

    static string DescribeApply(GameSession s) {
        if (s.GamePath.Length == 0) return L.T("還沒選擇遊戲", "No game chosen");
        if (!s.IsSettled) return "";
        if (!s.Install.Installed) return L.T("安裝時會一起寫入，不必另外套用", "Written during the installation; nothing to apply here");
        return s.Install.Loaded ? L.T("下次啟動遊戲生效", "Takes effect the next time the game starts") : L.T("確認漢化載入成功後才能套用", "Available once the patch is confirmed to load");
    }
}
}
