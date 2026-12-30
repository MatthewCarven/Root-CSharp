using Root;

namespace Root.Tests;

public class TuiTests
{
    [Fact]
    public void The_mouse_decoder_reports_left_presses_and_double_clicks()
    {
        var d = new MouseDecoder();
        Assert.Equal(new MouseInput(MouseAction.Click, 4, 2), d.Decode(4, 2, 0x1, 0));
        Assert.Null(d.Decode(4, 2, 0x0, 0)); // released
        Assert.Equal(new MouseInput(MouseAction.DoubleClick, 4, 2), d.Decode(4, 2, 0x1, MouseDecoder.DoubleClicked));
        Assert.Null(d.Decode(4, 2, 0x0, 0));
        Assert.Null(d.Decode(6, 3, 0x0, MouseDecoder.Moved));
    }

    [Fact]
    public void The_mouse_decoder_ignores_drags_and_the_other_buttons()
    {
        var d = new MouseDecoder();
        Assert.Null(d.Decode(1, 1, 0x2, 0)); // right down
        Assert.Equal(MouseAction.Click, d.Decode(1, 1, 0x3, 0)?.Action); // left down too
        Assert.Null(d.Decode(2, 1, 0x3, MouseDecoder.Moved)); // dragging
        Assert.Null(d.Decode(2, 1, 0x1, 0)); // right up
        Assert.Null(d.Decode(3, 1, 0x1, 0)); // still held: no new press
        Assert.Null(d.Decode(3, 1, 0x0, 0));
        Assert.Null(d.Decode(3, 1, 0x4, 0)); // the middle button
    }

    [Theory]
    [InlineData(0x00800000u, true)]  // ConPTY: +128
    [InlineData(0xFF800000u, false)] // ConPTY: -128
    [InlineData(0x00780000u, true)]  // a console window: +120
    [InlineData(0xFF880000u, false)] // a console window: -120
    public void The_mouse_decoder_reports_the_wheel_by_its_sign(uint buttons, bool up) =>
        Assert.Equal(new MouseInput(up ? MouseAction.WheelUp : MouseAction.WheelDown, 7, 3),
            new MouseDecoder().Decode(7, 3, buttons, MouseDecoder.Wheeled));

    [Fact]
    public void The_mouse_decoder_ignores_the_sideways_wheel()
    {
        var d = new MouseDecoder();
        Assert.Null(d.Decode(7, 3, 0x00780000, MouseDecoder.HWheeled));
        Assert.Equal(MouseAction.WheelDown, d.Decode(7, 3, 0xFF880000, MouseDecoder.Wheeled)?.Action);
        Assert.Equal(MouseAction.Click, d.Decode(7, 3, 0x1, 0)?.Action); // the turns didn't count as presses
    }

    [Theory]
    [InlineData(0x1F7u, 0x1B8u)] // what every shell here hands over: quick edit goes off, insert and auto-position stay
    [InlineData(0x0D7u, 0x098u)] // insert and auto-position off stay off
    [InlineData(0x007u, 0x018u)] // no extended flags: quick edit's state is unknown, so it's left alone
    public void The_picker_turns_on_the_mouse_and_quick_edit_off_only_when_it_can_be_put_back(uint found, uint expected) =>
        Assert.Equal(expected, Terminal.PickerInputMode(found));

    [Theory]
    [InlineData("abc", 3)]
    [InlineData("café", 4)]
    [InlineData("cafe\u0301", 4)] // e + combining acute
    [InlineData("漢字", 4)]
    [InlineData("✓", 1)]
    [InlineData("😀", 2)]
    [InlineData("", 0)]
    public void TextWidth_counts_terminal_columns(string text, int width) =>
        Assert.Equal(width, TextWidth.Of(text));

    [Theory]
    [InlineData("abcdef", 4, false, "abc…")]
    [InlineData(@"C:\one\two", 6, true, @"…e\two")]
    [InlineData("abc", 3, false, "abc")]
    [InlineData("漢字かな", 5, false, "漢字…")]
    [InlineData("abc", 0, false, "")]
    public void Shorten_cuts_with_an_ellipsis_at_the_chosen_end(string text, int width, bool keepEnd, string expected) =>
        Assert.Equal(expected, Canvas.Shorten(text, width, keepEnd ? Clip.Start : Clip.End));

    [Fact]
    public void Put_stops_at_the_right_edge_and_does_not_split_a_wide_character()
    {
        var c = new Canvas(10, 1);
        var next = c.Put(0, 0, "ab漢", Style.Plain, right: 3, clip: Clip.End);
        // "ab漢" is 4 columns for 3: shortened to "ab…".
        Assert.Equal(3, next);
        Assert.Equal("ab…       ", c.Row(0));

        var d = new Canvas(10, 1);
        d.Put(0, 0, "a漢字", Style.Plain, right: 4);
        Assert.Equal("a漢…      ", d.Row(0).Replace("\0", ""));
    }

    [Fact]
    public void Overwriting_half_of_a_wide_character_blanks_the_other_half()
    {
        var c = new Canvas(4, 1);
        c.Put(0, 0, "漢", Style.Plain);
        c.Put(1, 0, "x", Style.Plain);
        Assert.Equal(" x  ", c.Row(0));

        c.Put(2, 0, "字", Style.Plain);
        c.Put(2, 0, "y", Style.Plain);
        Assert.Equal(" xy ", c.Row(0));
    }

    [Fact]
    public void Control_characters_are_drawn_as_question_marks()
    {
        var c = new Canvas(10, 1);
        c.Put(0, 0, "a\u001b[2Jb\u009bc", Style.Plain);
        Assert.Equal("a?[2Jb?c  ", c.Row(0));
    }

    [Fact]
    public void Box_has_corners_edges_and_a_title()
    {
        var c = new Canvas(12, 3);
        c.Box(0, 0, 12, 3, Style.Plain, "hi");
        Assert.Equal("┌─ hi ─────┐", c.Row(0));
        Assert.Equal("│          │", c.Row(1));
        Assert.Equal("└──────────┘", c.Row(2));
    }

    [Fact]
    public void RowVt_switches_colour_only_where_it_changes()
    {
        var c = new Canvas(4, 1);
        c.Put(0, 0, "ab", new Style(Style.Red));
        c.Put(2, 0, "cd", new Style(Style.Red, Bold: true));
        Assert.Equal("\x1b[0;31mab\x1b[0;1;31mcd", c.RowVt(0));
    }

    [Fact]
    public void Style_uses_the_terminals_own_sixteen_colours()
    {
        static string Show(string s) => s.Replace("\x1b", "ESC");
        Assert.Equal("ESC[0m", Show(Style.Plain.Sgr()));
        Assert.Equal("ESC[0;7;94;100m", Show(new Style(Style.BrightBlue, Style.Grey, Reverse: true).Sgr()));
        Assert.Equal("ESC[0m", Show(new Style().Sgr()));
        Assert.Equal("ESC[0m", Show(new Canvas(1, 1).CellStyle(0, 0).Sgr()));
        Assert.Equal("ESC[0;30m", Show((Style.Plain with { Fg = Style.Black }).Sgr()));
    }

    [Fact]
    public void Style_writes_exact_colours_and_underline()
    {
        static string Show(string s) => s.Replace("\x1b", "ESC");
        Assert.Equal("ESC[0;1;4;38;2;95;135;175;48;2;0;0;0m",
            Show(new Style(Style.Rgb(0x5F87AF), Style.Rgb(0), Bold: true, Underline: true).Sgr()));
        Assert.Equal("ESC[0;4;7;100m", Show(new Style(Bg: Style.Grey, Reverse: true, Underline: true).Sgr()));
        Assert.Equal("ESC[0;38;2;255;255;255m", Show(new Style(Style.Rgb(0xFFFFFF)).Sgr()));
        Assert.Equal(Style.Rgb(0x5F87AF), new Style(Style.Rgb(0x5F87AF)).Fg);
    }

    [Fact]
    public void Box_can_have_heavy_lines()
    {
        var c = new Canvas(12, 3);
        c.Box(0, 0, 12, 3, Style.Plain, "hi", heavy: true);
        Assert.Equal("┏━ hi ━━━━━┓", c.Row(0));
        Assert.Equal("┃          ┃", c.Row(1));
        Assert.Equal("┗━━━━━━━━━━┛", c.Row(2));
    }

    [Fact]
    public void KeyPress_tells_ctrl_chords_from_altgr_and_text()
    {
        Assert.True(KeyPress.CtrlKey('b').IsCtrl('b'));
        Assert.False(KeyPress.CtrlKey('b').IsText);
        // AltGr arrives as Ctrl+Alt with a character: it types, it isn't a chord.
        var altGr = new KeyPress('E', '€', Ctrl: true, Alt: true);
        Assert.True(altGr.IsText);
        Assert.False(altGr.IsCtrl('e'));
        Assert.True(KeyPress.Text('x').IsText);
        Assert.False(KeyPress.Of(KeyPress.Enter).IsText);
    }

    [Fact]
    public void TextBox_edits_at_the_caret_and_steps_over_surrogate_pairs()
    {
        var box = new TextBox();
        foreach (var ch in "a😀b")
            box.Edit(KeyPress.Text(ch), out _);
        Assert.Equal("a😀b", box.Text);
        box.Edit(KeyPress.Of(KeyPress.Left), out _);
        box.Edit(KeyPress.Of(KeyPress.Left), out _);
        Assert.Equal(1, box.Caret); // before the emoji, not inside it
        box.Edit(KeyPress.Of(KeyPress.Delete), out var changed);
        Assert.True(changed);
        Assert.Equal("ab", box.Text);
    }

    [Fact]
    public void TextBox_ctrl_backspace_and_ctrl_w_delete_a_word()
    {
        var box = new TextBox();
        box.Set(@"code\root proj");
        box.Edit(KeyPress.Of(KeyPress.Back, ctrl: true), out _);
        Assert.Equal(@"code\root ", box.Text);
        box.Edit(KeyPress.CtrlKey('w'), out _);
        Assert.Equal(@"code\", box.Text);
        box.Edit(KeyPress.CtrlKey('w'), out _);
        Assert.Equal("", box.Text);
    }
}
