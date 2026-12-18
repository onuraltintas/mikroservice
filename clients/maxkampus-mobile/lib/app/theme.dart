import 'package:flutter/material.dart';

/// maxkampüs colours, the same values as maxkampus.com (eduivme tokens and the site's warm soft tone).
@immutable
class Palette extends ThemeExtension<Palette> {
  const Palette({required this.page, required this.surface, required this.muted, required this.border, required this.borderStrong,
      required this.text, required this.text2, required this.brand, required this.onBrand, required this.brandSoft, required this.brandText,
      required this.honey, required this.danger, required this.dangerSoft, required this.focus, required this.shadow});
  final Color page, surface, muted, border, borderStrong, text, text2, brand, onBrand, brandSoft, brandText, honey, danger, dangerSoft, focus;
  final List<BoxShadow> shadow;

  static const light = Palette(
      page: Color(0xFFF4F5F7), surface: Color(0xFFFFFFFF), muted: Color(0xFFF4F5F7), border: Color(0xFFE1E4E9), borderStrong: Color(0xFF7A8492),
      text: Color(0xFF1C2430), text2: Color(0xFF555F6D), brand: Color(0xFF1C2430), onBrand: Color(0xFFFFFFFF), brandSoft: Color(0xFFFDF3DC),
      brandText: Color(0xFF5C3D00), honey: Color(0xFFF2B33D), danger: Color(0xFFB42318), dangerSoft: Color(0xFFFEF3F2), focus: Color(0xFF1C2430),
      shadow: [BoxShadow(color: Color(0x0F1C2430), blurRadius: 2, offset: Offset(0, 1)),
        BoxShadow(color: Color(0x221C2430), blurRadius: 28, spreadRadius: -14, offset: Offset(0, 12))]);
  static const dark = Palette(
      page: Color(0xFF12161C), surface: Color(0xFF1A2029), muted: Color(0xFF222A35), border: Color(0xFF2B3340), borderStrong: Color(0xFF6B7686),
      text: Color(0xFFE6E9EE), text2: Color(0xFFA7B0BC), brand: Color(0xFFF2B33D), onBrand: Color(0xFF12161C), brandSoft: Color(0xFF3A3017),
      brandText: Color(0xFFF5C46A), honey: Color(0xFFF2B33D), danger: Color(0xFFFDA29B), dangerSoft: Color(0xFF3A1714), focus: Color(0xFFF2B33D),
      shadow: []);

  @override
  Palette copyWith() => this;
  @override
  Palette lerp(covariant Palette? other, double t) => t < .5 ? this : other ?? this;
}

extension PaletteX on BuildContext {
  Palette get colors => Theme.of(this).extension<Palette>()!;
}

const radiusCard = 16.0, radiusControl = 10.0;

ThemeData buildTheme(Brightness brightness) {
  final c = brightness == Brightness.dark ? Palette.dark : Palette.light;
  final shape = RoundedRectangleBorder(borderRadius: BorderRadius.circular(radiusControl));
  OutlineInputBorder field(Color color, [double width = 1]) =>
      OutlineInputBorder(borderRadius: BorderRadius.circular(radiusControl), borderSide: BorderSide(color: color, width: width));
  TextStyle heading(double size) => TextStyle(fontFamily: 'IBM Plex Sans', fontSize: size, height: 1.25, fontWeight: FontWeight.w700, color: c.text);
  final text = ThemeData(brightness: brightness, fontFamily: 'IBM Plex Sans').textTheme.apply(bodyColor: c.text, displayColor: c.text)
      .merge(TextTheme(headlineMedium: heading(26), headlineSmall: heading(22), titleLarge: heading(20), titleMedium: heading(17),
          bodyLarge: const TextStyle(fontSize: 16, height: 1.5), bodyMedium: const TextStyle(fontSize: 15, height: 1.5)));
  const button = TextStyle(fontFamily: 'IBM Plex Sans', fontSize: 16, fontWeight: FontWeight.w600);
  return ThemeData(
      brightness: brightness, fontFamily: 'IBM Plex Sans', textTheme: text, scaffoldBackgroundColor: c.page, extensions: [c],
      focusColor: c.focus.withValues(alpha: .18),
      colorScheme: ColorScheme(brightness: brightness, primary: c.brand, onPrimary: c.onBrand, primaryContainer: c.brandSoft, onPrimaryContainer: c.brandText,
          secondary: c.honey, onSecondary: const Color(0xFF1C2430), error: c.danger, onError: c.surface, surface: c.surface, onSurface: c.text,
          onSurfaceVariant: c.text2, outline: c.borderStrong, outlineVariant: c.border, surfaceContainerHighest: c.muted),
      appBarTheme: AppBarTheme(backgroundColor: c.page, foregroundColor: c.text, elevation: 0, scrolledUnderElevation: 0, centerTitle: false, titleTextStyle: heading(20)),
      inputDecorationTheme: InputDecorationTheme(filled: true, fillColor: c.surface, labelStyle: TextStyle(color: c.text2), errorMaxLines: 3, helperMaxLines: 3,
          contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 15),
          border: field(c.borderStrong), enabledBorder: field(c.borderStrong), focusedBorder: field(c.focus, 2), errorBorder: field(c.danger), focusedErrorBorder: field(c.danger, 2)),
      filledButtonTheme: FilledButtonThemeData(style: FilledButton.styleFrom(minimumSize: const Size(48, 50), shape: shape, textStyle: button)),
      outlinedButtonTheme: OutlinedButtonThemeData(style: OutlinedButton.styleFrom(minimumSize: const Size(48, 50), shape: shape, textStyle: button, side: BorderSide(color: c.borderStrong))),
      textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(minimumSize: const Size(48, 48), shape: shape, textStyle: button.copyWith(fontSize: 15))),
      navigationBarTheme: NavigationBarThemeData(backgroundColor: c.surface, surfaceTintColor: Colors.transparent, indicatorColor: c.brandSoft, height: 68,
          iconTheme: WidgetStateProperty.resolveWith((s) => IconThemeData(color: s.contains(WidgetState.selected) ? c.brandText : c.text2)),
          labelTextStyle: WidgetStateProperty.resolveWith((s) => TextStyle(fontFamily: 'IBM Plex Sans', fontSize: 12, fontWeight: FontWeight.w600,
              color: s.contains(WidgetState.selected) ? c.brandText : c.text2))),
      navigationRailTheme: NavigationRailThemeData(backgroundColor: c.surface, indicatorColor: c.brandSoft),
      // Honey is kept for "today" and "now"; a chosen chip uses the brand colour.
      chipTheme: ChipThemeData(backgroundColor: c.surface, selectedColor: c.brandSoft, checkmarkColor: c.brandText, side: BorderSide(color: c.borderStrong), shape: shape,
          labelStyle: TextStyle(fontFamily: 'IBM Plex Sans', fontSize: 14, fontWeight: FontWeight.w600, color: c.text)),
      dividerTheme: DividerThemeData(color: c.border, space: 1),
      snackBarTheme: SnackBarThemeData(behavior: SnackBarBehavior.floating, shape: shape));
}
