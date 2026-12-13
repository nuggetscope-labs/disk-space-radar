using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace DiskRadar
{
    /// <summary>
    /// Colours and control styles for the whole app, in the Windows 11 (Fluent) style.
    /// Follows the Windows light/dark setting at start-up; windows get the Mica backdrop where Windows supports it.
    /// </summary>
    public static class Theme
    {
        public static readonly bool Light = ReadLight();

        // Surfaces: the window (Mica or a solid fallback), the content layer, cards.
        public static readonly Brush WindowBg = Make(Light ? "#FFF3F3F3" : "#FF202020");
        public static readonly Brush LayerBg = Make(Light ? "#80FFFFFF" : "#4C3A3A3A");
        public static readonly Brush PanelBg = Make(Light ? "#FFF9F9F9" : "#FF1C1C1C");
        public static readonly Brush CardBg = Make(Light ? "#B3FFFFFF" : "#0DFFFFFF");
        public static readonly Brush CardHover = Make(Light ? "#80F9F9F9" : "#15FFFFFF");
        public static readonly Brush Divider = Make(Light ? "#14000000" : "#17FFFFFF");
        public static readonly Brush Stroke = Make(Light ? "#0F000000" : "#12FFFFFF");
        public static readonly Brush Track = Make(Light ? "#1F000000" : "#2EFFFFFF");
        public static readonly Brush Text = Make(Light ? "#FF1B1B1B" : "#FFF3F3F3");
        public static readonly Brush TextMuted = Make(Light ? "#FF5F5F5F" : "#FFC5C5C5");
        public static readonly Brush TextFaint = Make(Light ? "#FF8A8A8A" : "#FF8F8F8F");
        public static readonly Brush Accent = Make(Light ? "#FF2F6FE0" : "#FF4C8DFF");
        public static readonly Brush AccentSoft = Make(Light ? "#262F6FE0" : "#334C8DFF");
        public static readonly Brush Amber = Make(Light ? "#FFB7700C" : "#FFF5C26B");
        public static readonly Brush KeyCap = Make(Light ? "#0F000000" : "#0FFFFFFF");

        public static readonly Brush Green = Make(Light ? "#FF128A4A" : "#FF3DD68C");
        public static readonly Brush Red = Make(Light ? "#FFC42B1C" : "#FFFF6B6B");
        public static readonly Brush Purple = Make(Light ? "#FF7351D1" : "#FFA78BFA");

        public static readonly FontFamily UiFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
        public static readonly FontFamily DisplayFont = new FontFamily("Segoe UI Variable Display, Segoe UI");
        public static readonly FontFamily IconFont = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");

        public static Brush Make(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        public static Style S(string key) { return (Style)Application.Current.Resources[key]; }

        public static void Install()
        {
            if (Application.Current == null || Application.Current.Resources.Contains("Primary")) return;
            string xaml = Xaml;
            var tokens = Light ? LightTokens : DarkTokens;
            for (int i = 0; i < tokens.GetLength(0); i++) xaml = xaml.Replace("{{" + tokens[i, 0] + "}}", tokens[i, 1]);
            var dict = (ResourceDictionary)XamlReader.Parse(xaml);
            Application.Current.Resources.MergedDictionaries.Add(dict);
        }

        private static bool ReadLight()
        {
            // --light / --dark override the Windows setting (handy for previews and screenshots)
            foreach (var a in Environment.GetCommandLineArgs())
            {
                if (string.Equals(a, "--light", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(a, "--dark", StringComparison.OrdinalIgnoreCase)) return false;
            }
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 1;
                }
            }
            catch { return false; }
        }

        // ---------------------------------------------------------------- window chrome (Mica, title bar colour)

        [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
        [DllImport("dwmapi.dll")] private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins m);
        [StructLayout(LayoutKind.Sequential)] private struct Margins { public int L, R, T, B; }

        /// <summary>True on Windows 11 22H2 and later, where windows can use the Mica backdrop.</summary>
        public static bool MicaSupported { get { return Environment.OSVersion.Version.Build >= 22621; } }

        /// <summary>
        /// Gives a window a title bar that matches the theme, and the Mica backdrop where supported.
        /// Call before the window is shown. Without Mica the window keeps a solid background.
        /// </summary>
        public static void ApplyChrome(Window w)
        {
            w.Background = WindowBg;
            w.SourceInitialized += (s, e) =>
            {
                try
                {
                    var hwnd = new WindowInteropHelper(w).Handle;
                    int dark = Light ? 0 : 1;
                    DwmSetWindowAttribute(hwnd, 20, ref dark, 4);              // DWMWA_USE_IMMERSIVE_DARK_MODE
                    if (!MicaSupported) return;
                    int mica = 2;                                             // DWMSBT_MAINWINDOW (Mica)
                    if (DwmSetWindowAttribute(hwnd, 38, ref mica, 4) != 0) return;
                    var m = new Margins { L = -1, R = -1, T = -1, B = -1 };
                    DwmExtendFrameIntoClientArea(hwnd, ref m);
                    var src = HwndSource.FromHwnd(hwnd);
                    if (src != null && src.CompositionTarget != null) src.CompositionTarget.BackgroundColor = Colors.Transparent;
                    w.Background = Brushes.Transparent;
                }
                catch { }
            };
        }

        // ---------------------------------------------------------------- styles

        private static readonly string[,] DarkTokens =
        {
            { "Text", "#FFF3F3F3" }, { "TextMuted", "#FFC5C5C5" }, { "Accent", "#FF4C8DFF" }, { "AccentSoft", "#334C8DFF" },
            { "Hover", "#0FFFFFFF" }, { "Pressed", "#08FFFFFF" }, { "Subtle", "#0FFFFFFF" }, { "SubtleBorder", "#12FFFFFF" },
            { "Field", "#0BFFFFFF" }, { "FieldBorder", "#1FFFFFFF" }, { "Knob", "#FFCFCFCF" }, { "SwitchOff", "#00000000" }, { "SwitchBorder", "#9AFFFFFF" },
            { "Popup", "#FF2C2C2C" }, { "PopupBorder", "#FF3D3D3D" }, { "Thumb", "#55FFFFFF" }, { "OnAccent", "#FF000000" },
        };
        private static readonly string[,] LightTokens =
        {
            { "Text", "#FF1B1B1B" }, { "TextMuted", "#FF5F5F5F" }, { "Accent", "#FF2F6FE0" }, { "AccentSoft", "#262F6FE0" },
            { "Hover", "#0A000000" }, { "Pressed", "#05000000" }, { "Subtle", "#B3FFFFFF" }, { "SubtleBorder", "#1A000000" },
            { "Field", "#B3FFFFFF" }, { "FieldBorder", "#22000000" }, { "Knob", "#FF5F5F5F" }, { "SwitchOff", "#05000000" }, { "SwitchBorder", "#8A000000" },
            { "Popup", "#FFF9F9F9" }, { "PopupBorder", "#FFE0E0E0" }, { "Thumb", "#55000000" }, { "OnAccent", "#FFFFFFFF" },
        };

        private const string Xaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>

  <!-- Buttons: one template, with a soft hover overlay -->
  <ControlTemplate x:Key='BtnTemplate' TargetType='Button'>
    <Grid>
      <Border x:Name='bd' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}'
              BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='{TemplateBinding Tag}'/>
      <Border x:Name='hover' Background='{{Hover}}' CornerRadius='{TemplateBinding Tag}' Visibility='Hidden'/>
      <ContentPresenter Margin='{TemplateBinding Padding}' HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}' VerticalAlignment='Center'/>
    </Grid>
    <ControlTemplate.Triggers>
      <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='hover' Property='Visibility' Value='Visible'/></Trigger>
      <Trigger Property='IsPressed' Value='True'><Setter TargetName='hover' Property='Background' Value='{{Pressed}}'/><Setter Property='Opacity' Value='0.85'/></Trigger>
      <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.4'/></Trigger>
    </ControlTemplate.Triggers>
  </ControlTemplate>

  <Style x:Key='Ghost' TargetType='Button'>
    <Setter Property='Template' Value='{StaticResource BtnTemplate}'/>
    <Setter Property='Tag'><Setter.Value><CornerRadius>4</CornerRadius></Setter.Value></Setter>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='Foreground' Value='{{Text}}'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Padding' Value='12,6'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='HorizontalContentAlignment' Value='Center'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
  </Style>
  <Style x:Key='Subtle' TargetType='Button' BasedOn='{StaticResource Ghost}'>
    <Setter Property='Background' Value='{{Subtle}}'/>
    <Setter Property='BorderBrush' Value='{{SubtleBorder}}'/>
    <Setter Property='BorderThickness' Value='1'/>
  </Style>
  <Style x:Key='Primary' TargetType='Button' BasedOn='{StaticResource Ghost}'>
    <Setter Property='Background' Value='{{Accent}}'/>
    <Setter Property='Foreground' Value='{{OnAccent}}'/>
    <Setter Property='FontWeight' Value='SemiBold'/>
  </Style>
  <Style x:Key='Chip' TargetType='Button' BasedOn='{StaticResource Ghost}'>
    <Setter Property='Tag'><Setter.Value><CornerRadius>4</CornerRadius></Setter.Value></Setter>
    <Setter Property='Background' Value='{{Subtle}}'/>
    <Setter Property='BorderBrush' Value='{{SubtleBorder}}'/>
    <Setter Property='BorderThickness' Value='1'/>
    <Setter Property='Padding' Value='12,5'/>
    <Setter Property='Foreground' Value='{{TextMuted}}'/>
    <Setter Property='Margin' Value='0,0,6,6'/>
  </Style>
  <Style x:Key='IconButton' TargetType='Button' BasedOn='{StaticResource Ghost}'>
    <Setter Property='FontFamily' Value='Segoe Fluent Icons, Segoe MDL2 Assets'/>
    <Setter Property='FontSize' Value='14'/>
    <Setter Property='Width' Value='32'/>
    <Setter Property='Height' Value='32'/>
    <Setter Property='Padding' Value='0'/>
    <Setter Property='Foreground' Value='{{TextMuted}}'/>
  </Style>
  <!-- Left navigation items: full-width, content aligned left -->
  <Style x:Key='Nav' TargetType='Button' BasedOn='{StaticResource Ghost}'>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Padding' Value='0'/>
    <Setter Property='Margin' Value='0,1'/>
  </Style>

  <!-- Text fields -->
  <Style x:Key='Bare' TargetType='TextBox'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Foreground' Value='{{Text}}'/>
    <Setter Property='CaretBrush' Value='{{Accent}}'/>
    <Setter Property='SelectionBrush' Value='{{Accent}}'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <ScrollViewer x:Name='PART_ContentHost' Focusable='False' VerticalAlignment='Center'
                        HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Field' TargetType='TextBox' BasedOn='{StaticResource Bare}'>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='TextBox'>
          <Border x:Name='bd' Background='{{Field}}' BorderBrush='{{FieldBorder}}' BorderThickness='1' CornerRadius='4' Padding='10,6'>
            <ScrollViewer x:Name='PART_ContentHost' Focusable='False' HorizontalScrollBarVisibility='Hidden' VerticalScrollBarVisibility='Hidden'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='{{Accent}}'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Toggle switch (CheckBox), Windows 11 style -->
  <Style TargetType='CheckBox'>
    <Setter Property='Foreground' Value='{{Text}}'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <Grid Background='Transparent'>
            <Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='Auto'/></Grid.ColumnDefinitions>
            <ContentPresenter VerticalAlignment='Center' Margin='0,0,20,0'/>
            <Border x:Name='track' Grid.Column='1' Width='40' Height='20' CornerRadius='10' Background='{{SwitchOff}}'
                    BorderBrush='{{SwitchBorder}}' BorderThickness='1' VerticalAlignment='Center'>
              <Ellipse x:Name='knob' Width='12' Height='12' Fill='{{Knob}}' HorizontalAlignment='Left' Margin='3,0,0,0'/>
            </Border>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='knob' Property='Width' Value='14'/><Setter TargetName='knob' Property='Height' Value='14'/>
            </Trigger>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='track' Property='Background' Value='{{Accent}}'/>
              <Setter TargetName='track' Property='BorderBrush' Value='{{Accent}}'/>
              <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
              <Setter TargetName='knob' Property='Margin' Value='0,0,3,0'/>
              <Setter TargetName='knob' Property='Fill' Value='{{OnAccent}}'/>
            </Trigger>
            <Trigger Property='IsEnabled' Value='False'><Setter Property='Opacity' Value='0.45'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Lists: rounded rows with the Windows 11 selection pill -->
  <Style TargetType='ListBox'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Padding' Value='0'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='ScrollViewer.HorizontalScrollBarVisibility' Value='Disabled'/>
  </Style>
  <Style TargetType='ListBoxItem'>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='Margin' Value='4,1'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ListBoxItem'>
          <Grid>
            <Border x:Name='bd' Background='Transparent' CornerRadius='4'/>
            <Border x:Name='pill' Width='3' Height='16' CornerRadius='1.5' Background='{{Accent}}' HorizontalAlignment='Left' Visibility='Hidden'/>
            <ContentPresenter/>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='Background' Value='{{Hover}}'/></Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='bd' Property='Background' Value='{{Hover}}'/>
              <Setter TargetName='pill' Property='Visibility' Value='Visible'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>

  <!-- Slim scrollbars -->
  <ControlTemplate x:Key='ThumbT' TargetType='Thumb'>
    <Border Background='{{Thumb}}' CornerRadius='3'/>
  </ControlTemplate>
  <Style TargetType='ScrollBar'>
    <Setter Property='Background' Value='Transparent'/>
    <Setter Property='MinWidth' Value='0'/>
    <Setter Property='MinHeight' Value='0'/>
    <Setter Property='Width' Value='6'/>
    <Setter Property='Margin' Value='4,2,2,2'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ScrollBar'>
          <Track x:Name='PART_Track' IsDirectionReversed='True'>
            <Track.Thumb><Thumb Template='{StaticResource ThumbT}'/></Track.Thumb>
          </Track>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
    <Style.Triggers>
      <Trigger Property='Orientation' Value='Horizontal'>
        <Setter Property='Width' Value='Auto'/>
        <Setter Property='Height' Value='6'/>
        <Setter Property='Template'>
          <Setter.Value>
            <ControlTemplate TargetType='ScrollBar'>
              <Track x:Name='PART_Track'>
                <Track.Thumb><Thumb Template='{StaticResource ThumbT}'/></Track.Thumb>
              </Track>
            </ControlTemplate>
          </Setter.Value>
        </Setter>
      </Trigger>
    </Style.Triggers>
  </Style>

  <!-- Menus and tooltips -->
  <Style TargetType='ContextMenu'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ContextMenu'>
          <Border Background='{{Popup}}' BorderBrush='{{PopupBorder}}' BorderThickness='1' CornerRadius='8' Padding='4'>
            <StackPanel IsItemsHost='True'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='MenuItem'>
    <Setter Property='Foreground' Value='{{Text}}'/>
    <Setter Property='FontSize' Value='13'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='MenuItem'>
          <Border x:Name='bd' Background='Transparent' CornerRadius='4' Padding='12,7' MinWidth='210'>
            <ContentPresenter ContentSource='Header' RecognizesAccessKey='True'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='bd' Property='Background' Value='{{Hover}}'/></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='MenuSep' TargetType='Separator'>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Separator'><Border Height='1' Background='{{PopupBorder}}' Margin='6,4'/></ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style TargetType='ToolTip'>
    <Setter Property='OverridesDefaultStyle' Value='True'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ToolTip'>
          <Border Background='{{Popup}}' BorderBrush='{{PopupBorder}}' BorderThickness='1' CornerRadius='6' Padding='8,5'>
            <ContentPresenter TextBlock.Foreground='{{Text}}' TextBlock.FontSize='12'/>
          </Border>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";
    }
}
