using System;
using System.IO;
using Path = System.IO.Path; // Tizen.NUI also has a Path type.
using CleanHome.Core.Logic;
using CleanHome.Core.Models;
using Tizen.NUI;
using Tizen.NUI.BaseComponents;
using NuiTimer = Tizen.NUI.Timer;

namespace CleanHome.Tizen.UI
{
    internal static class UiKit
    {
        public const float StageWidth = 1920f;
        public const float StageHeight = 1080f;
        public const string FontFamily = "Outfit";

        public static readonly Color StageBg = Hex(0x05, 0x08, 0x0C, 1.0f);
        public static readonly Color PureBlack = new Color(0f, 0f, 0f, 1f);
        public static readonly Color PureWhite = new Color(1f, 1f, 1f, 1f);
        public static readonly Color TextPrimary = Hex(0xF3, 0xF5, 0xF8, 1.0f);
        public static readonly Color TextHigh = Hex(0xF3, 0xF5, 0xF8, 0.82f);
        public static readonly Color TextMuted = Hex(0xF3, 0xF5, 0xF8, 0.60f);
        public static readonly Color TextDate = Hex(0xF3, 0xF5, 0xF8, 0.55f);
        public static readonly Color TextSubtle = Hex(0xF3, 0xF5, 0xF8, 0.35f);
        public static readonly Color TextDark = Hex(0x11, 0x11, 0x11, 1.0f);
        public static readonly Color TextDarkSub = new Color(0f, 0f, 0f, 0.50f);
        public static readonly Color ConnectedText = Hex(0x73, 0xE6, 0xA0, 1.0f);
        public static readonly Color ConnectedSub = Hex(0x55, 0xD9, 0x82, 1.0f);
        public static readonly Color GreenDot = Hex(0x4A, 0xDE, 0x80, 1.0f);
        public static readonly Color GridTileBg = Hex(0x1C, 0x1C, 0x1E, 1.0f);
        public static readonly Color ChannelCardBg = Hex(0x0A, 0x0E, 0x16, 0.72f);
        public static readonly Color ChannelCellBg = Hex(0x0A, 0x0E, 0x16, 0.78f);
        public static readonly Color PopoverBg = Hex(0x10, 0x15, 0x1D, 0.92f);
        public static readonly Color ToastBg = Hex(0x12, 0x18, 0x20, 0.94f);
        public static readonly Color GlassBorder = new Color(1f, 1f, 1f, 0.12f);
        public static readonly Color SubtleBorder = new Color(1f, 1f, 1f, 0.10f);
        public static readonly Color ChipBg = new Color(1f, 1f, 1f, 0.30f);

        public static AlphaFunction EaseOutCubic() =>
            new AlphaFunction(new Vector2(0.2f, 0.8f), new Vector2(0.2f, 1.0f));

        public static AlphaFunction EaseFocus() =>
            new AlphaFunction(new Vector2(0.2f, 0.7f), new Vector2(0.2f, 1.0f));

        public static AlphaFunction EaseCrossfade() =>
            new AlphaFunction(new Vector2(0.42f, 0.0f), new Vector2(1.0f, 1.0f));

        public static Color Hex(byte r, byte g, byte b, float a = 1.0f) =>
            new Color(r / 255f, g / 255f, b / 255f, a);

        public static Color ParseHex(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex)) return fallback;
            var s = hex[0] == '#' ? hex.Substring(1) : hex;
            if (s.Length != 6) return fallback;
            if (byte.TryParse(s.Substring(0, 2), System.Globalization.NumberStyles.HexNumber, null, out var r) &&
                byte.TryParse(s.Substring(2, 2), System.Globalization.NumberStyles.HexNumber, null, out var g) &&
                byte.TryParse(s.Substring(4, 2), System.Globalization.NumberStyles.HexNumber, null, out var b))
            {
                return Hex(r, g, b, 1.0f);
            }
            return fallback;
        }

        public static string ResPath(string resDir, string relativePath)
        {
            if (string.IsNullOrEmpty(relativePath)) return string.Empty;
            if (Path.IsPathRooted(relativePath)) return relativePath;
            return string.IsNullOrEmpty(resDir) ? relativePath : Path.Combine(resDir, relativePath);
        }

        public static string ReorderArrowsText(int index, int count)
        {
            if (count <= 1) return string.Empty;
            if (index <= 0) return "\u25B6";
            if (index >= count - 1) return "\u25C0";
            return "\u25C0   \u25B6";
        }

        public static void SetCornerRadius(View view, float radius)
        {
            if (view == null || radius <= 0f) return;
            // VERIFY: renders on TV (View.CornerRadius is float in API 8 with no since_tizen).
            view.CornerRadius = radius;
        }

        public static void SetCenteredScalePivot(View view)
        {
            // VERIFY: PositionUsesPivotPoint=false with PivotPoint=Center keeps top-left Position while scaling from center on API 8.
            view.PivotPoint = PivotPoint.Center;
            view.PositionUsesPivotPoint = false;
        }

        public static TextLabel MakeLabel(
            float pixelSize,
            Color color,
            bool medium = false,
            bool shadow = false,
            HorizontalAlignment hAlign = HorizontalAlignment.Begin,
            VerticalAlignment vAlign = VerticalAlignment.Center)
        {
            var label = new TextLabel
            {
                FontFamily = FontFamily,
                PixelSize = pixelSize,
                TextColor = color,
                HorizontalAlignment = hAlign,
                VerticalAlignment = vAlign,
                MultiLine = false,
                Ellipsis = true
            };

            using (var style = new PropertyMap())
            {
                style.Add("weight", new PropertyValue(medium ? "medium" : "light"));
                label.FontStyle = style;
            }

            if (shadow)
            {
                // VERIFY: TextLabel.Shadow PropertyMap keys ("offset", "color", "blurRadius") on Tizen.NET.API8.
                using (var sh = new PropertyMap())
                {
                    sh.Add("offset", new PropertyValue(new Vector2(0f, 2f)));
                    sh.Add("color", new PropertyValue(new Color(0f, 0f, 0f, 0.6f)));
                    sh.Add("blurRadius", new PropertyValue(6f));
                    label.Shadow = sh;
                }
            }

            return label;
        }

        public static PropertyMap MakeVerticalGradient(Color top, Color bottom, Color mid = null, float midOffset = 0.5f)
        {
            // VERIFY: GradientVisual stop properties and OutputVisualMap in Tizen.NET.API8.
            using (var offsets = new PropertyArray())
            using (var colors = new PropertyArray())
            {
                // VisualMap is not IDisposable in API 8; only the PropertyMap it outputs is.
                var visual = new GradientVisual();
                offsets.Add(new PropertyValue(0.0f));
                colors.Add(new PropertyValue(top));
                if (mid != null)
                {
                    offsets.Add(new PropertyValue(midOffset));
                    colors.Add(new PropertyValue(mid));
                }
                offsets.Add(new PropertyValue(1.0f));
                colors.Add(new PropertyValue(bottom));

                visual.StartPosition = new Vector2(0.0f, -0.5f);
                visual.EndPosition = new Vector2(0.0f, 0.5f);
                visual.StopOffset = offsets;
                visual.StopColor = colors;
                return visual.OutputVisualMap;
            }
        }

        public static PropertyMap MakeRadialGradient(Color centerColor, Vector2 center, float radius, float fadeStop = 1.0f)
        {
            using (var offsets = new PropertyArray())
            using (var colors = new PropertyArray())
            {
                var transparent = new Color(centerColor.R, centerColor.G, centerColor.B, 0f);
                var visual = new GradientVisual();
                offsets.Add(new PropertyValue(0.0f));
                colors.Add(new PropertyValue(centerColor));
                offsets.Add(new PropertyValue(fadeStop));
                colors.Add(new PropertyValue(transparent));
                if (fadeStop < 1.0f)
                {
                    offsets.Add(new PropertyValue(1.0f));
                    colors.Add(new PropertyValue(transparent));
                }

                visual.Center = center;
                visual.Radius = radius;
                visual.Units = GradientVisualUnitsType.ObjectBoundingBox;
                visual.StopOffset = offsets;
                visual.StopColor = colors;
                return visual.OutputVisualMap;
            }
        }

        // Set once in Program.OnCreate; views without their own resDir (borders) resolve assets against it.
        public static string ResDir = string.Empty;

        // BorderVisual draws square corners on the TV (API 8 ignores CornerRadius for it), so borders are white
        // 9-patches from tools/make-border-9patch.py; only color's alpha is used. Add a size there before using it here.
        public static View MakeBorderOverlay(float width, float height, Color color, float borderSize, float radius)
        {
            var view = MakeAsyncImage();
            view.Size = new Size(width, height);
            view.Position = new Position(0f, 0f);
            view.Opacity = color.A;
            view.ResourceUrl = ResPath(ResDir, "ui/border-" + (int)borderSize + "-r" + (int)radius + ".9.png");
            return view;
        }

        public static View MakeFocusPlate(float width, float height, float radius)
        {
            var plate = new View
            {
                Size = new Size(width, height),
                Opacity = 0f
            };
            SetCenteredScalePivot(plate);
            using (var grad = MakeVerticalGradient(
                new Color(1f, 1f, 1f, 0.42f),
                new Color(1f, 1f, 1f, 0.26f),
                new Color(1f, 1f, 1f, 0.18f),
                0.58f))
            {
                plate.Background = grad;
            }
            SetCornerRadius(plate, radius);
            return plate;
        }

        public static View MakeFocusRing(float width, float height, float radius)
        {
            var ring = MakeBorderOverlay(width, height, PureWhite, 4f, radius);
            ring.Opacity = 0f;
            SetCenteredScalePivot(ring);
            return ring;
        }

        // No ImageView.DesiredWidth/Height: in API 8 they make every ResourceUrl set read the file header on the
        // UI thread, and the TV's build divides by zero on some app icons (All Apps crash on the Q60A).
        public static ImageView MakeAsyncImage()
        {
            return new ImageView
            {
                SynchronosLoading = false,
                ReleasePolicy = ReleasePolicyType.Detached
            };
        }

        public static void ApplyGlassDockBackground(View container, float radius)
        {
            using (var grad = MakeVerticalGradient(
                new Color(1f, 1f, 1f, 0.10f),
                new Color(1f, 1f, 1f, 0.06f),
                new Color(1f, 1f, 1f, 0.04f),
                0.60f))
            {
                container.Background = grad;
            }
            SetCornerRadius(container, radius);
        }

        public static void SetTextIfChanged(TextLabel label, string text)
        {
            if (label == null) return;
            var safe = text ?? string.Empty;
            if (!string.Equals(label.Text, safe, StringComparison.Ordinal))
            {
                label.Text = safe;
            }
        }

        public static void StopAndDispose(ref Animation anim)
        {
            if (anim == null) return;
            try
            {
                anim.Stop();
                anim.Clear();
                anim.Dispose();
            }
            catch
            {
                // Ignore teardown errors on disposed native animation handles.
            }
            anim = null;
        }

        public static void StopAndDispose(ref NuiTimer timer)
        {
            if (timer == null) return;
            try
            {
                timer.Stop();
                timer.Dispose();
            }
            catch
            {
                // Ignore teardown errors on disposed native timer handles.
            }
            timer = null;
        }

        public static void SetScaledImageUrl(ImageView img, string url, int width, int height)
        {
            using (var map = new PropertyMap())
            {
                map.Add(Visual.Property.Type, new PropertyValue((int)Visual.Type.Image));
                map.Add(ImageVisualProperty.URL, new PropertyValue(url));
                map.Add(ImageVisualProperty.DesiredWidth, new PropertyValue(width));
                map.Add(ImageVisualProperty.DesiredHeight, new PropertyValue(height));
                map.Add(ImageVisualProperty.FittingMode, new PropertyValue((int)FittingModeType.ScaleToFill));
                map.Add(ImageVisualProperty.SynchronousLoading, new PropertyValue(false));
                map.Add(ImageVisualProperty.ReleasePolicy, new PropertyValue((int)ReleasePolicyType.Detached));
                img.Image = map;
            }
        }

        public static void ClearImage(ImageView img)
        {
            if (img == null) return;
            // Unconditional: views loaded by SetScaledImageUrl keep ResourceUrl empty.
            img.ResourceUrl = string.Empty;
        }

        public static void ResolveAppTileArtwork(
            AppEntry app,
            string resDir,
            string liveTvFallbackIcon,
            out string imagePath,
            out bool isFullCard,
            out bool isDarkTile,
            out string fallbackImagePath,
            out string monogram,
            out Color monogramColor)
        {
            imagePath = string.Empty;
            isFullCard = false;
            isDarkTile = false;
            fallbackImagePath = string.Empty;
            monogram = AppCurator.Initial(app != null ? app.Name : "?");
            monogramColor = TextPrimary;

            if (app == null) return;

            var brand = AppCurator.BrandFor(app.Name);
            if (brand != null && brand.IsDark) isDarkTile = true;

            if (string.Equals(app.Id, AppConstants.LiveTvApp, StringComparison.Ordinal))
            {
                var tvIcon = !string.IsNullOrEmpty(app.IconPath)
                    ? app.IconPath
                    : (!string.IsNullOrEmpty(liveTvFallbackIcon) ? liveTvFallbackIcon : ResPath(resDir, "icons/livetv-card.png"));
                imagePath = tvIcon;
                isFullCard = true;
                fallbackImagePath = ResPath(resDir, "icons/tv.png");
                return;
            }

            if (string.Equals(app.Id, AppConstants.SettingsApp, StringComparison.Ordinal))
            {
                isDarkTile = true;
                imagePath = ResPath(resDir, "icons/gear.png");
                isFullCard = false;
                return;
            }

            if (brand != null && brand.IsCard && !string.IsNullOrEmpty(brand.IconResource))
            {
                imagePath = ResPath(resDir, brand.IconResource);
                isFullCard = true;
                return;
            }

            if (!string.IsNullOrEmpty(app.IconPath))
            {
                imagePath = app.IconPath;
                isFullCard = true;
                if (brand != null && !string.IsNullOrEmpty(brand.IconResource))
                {
                    fallbackImagePath = ResPath(resDir, brand.IconResource);
                }
                else if (brand != null && !string.IsNullOrEmpty(brand.Letter))
                {
                    monogram = brand.Letter;
                    monogramColor = ParseHex(brand.ColorHex, TextPrimary);
                }
                return;
            }

            if (brand != null && !string.IsNullOrEmpty(brand.IconResource))
            {
                imagePath = ResPath(resDir, brand.IconResource);
                isFullCard = false;
                return;
            }

            if (brand != null && !string.IsNullOrEmpty(brand.Letter))
            {
                monogram = brand.Letter;
                monogramColor = ParseHex(brand.ColorHex, TextPrimary);
            }
        }
    }
}
