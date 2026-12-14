import 'package:flutter/material.dart';
import 'package:google_fonts/google_fonts.dart';

import '../theme/tokens.g.dart';

/// Material 3 theme from the shared design tokens (design/tokens.json → tokens.g.dart).
/// [googleFonts] false (screen tests) uses the families "Inter" and "Jakarta" the test loads from local files.
ThemeData buildTheme(Brightness b, {bool googleFonts = true}) {
  final c = b == Brightness.dark ? SiteColors.dark : SiteColors.light;
  final scheme = ColorScheme(
    brightness: b, primary: c.brand, onPrimary: c.onBrand, secondary: c.brand2, onSecondary: c.onBrand, tertiary: c.accent, onTertiary: Colors.white,
    error: c.danger, onError: Colors.white, surface: c.surface, onSurface: c.text, surfaceContainerHighest: c.surface2, outline: c.borderStrong, outlineVariant: c.border,
    primaryContainer: c.brandSoft, onPrimaryContainer: c.brandStrong, surfaceContainerLow: c.surface, surfaceContainer: c.surface2,
  );
  // google_fonts returns material_ui's TextTheme, so take only the family name from it.
  final body = ThemeData(brightness: b, fontFamily: googleFonts ? GoogleFonts.inter().fontFamily : 'Inter').textTheme.apply(bodyColor: c.text, displayColor: c.text);
  TextStyle? h(TextStyle? s, double size, FontWeight w) => googleFonts
      ? GoogleFonts.plusJakartaSans(textStyle: s, fontSize: size, fontWeight: w, color: c.text, letterSpacing: -0.2)
      : s?.copyWith(fontFamily: 'Jakarta', fontSize: size, fontWeight: w, color: c.text, letterSpacing: -0.2);
  final text = body.copyWith(
    headlineMedium: h(body.headlineMedium, 26, FontWeight.w800), headlineSmall: h(body.headlineSmall, 22, FontWeight.w800),
    titleLarge: h(body.titleLarge, 19, FontWeight.w700), titleMedium: h(body.titleMedium, 16, FontWeight.w700));
  final radius = BorderRadius.circular(SiteTokens.radiusMd);
  final label = text.labelLarge?.copyWith(fontWeight: FontWeight.w700, fontSize: 15);
  return ThemeData(
    useMaterial3: true, brightness: b, colorScheme: scheme, textTheme: text, scaffoldBackgroundColor: c.page, extensions: [c],
    appBarTheme: AppBarTheme(backgroundColor: c.page, foregroundColor: c.text, elevation: 0, scrolledUnderElevation: 0, titleTextStyle: text.titleLarge),
    cardTheme: CardThemeData(color: c.surface, elevation: 0, margin: EdgeInsets.zero,
        shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(SiteTokens.radiusLg), side: BorderSide(color: c.border))),
    inputDecorationTheme: InputDecorationTheme(
      filled: true, fillColor: c.surface, contentPadding: const EdgeInsets.symmetric(horizontal: 14, vertical: 14),
      border: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: c.borderStrong)),
      enabledBorder: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: c.borderStrong)),
      focusedBorder: OutlineInputBorder(borderRadius: radius, borderSide: BorderSide(color: c.brand, width: 2))),
    filledButtonTheme: FilledButtonThemeData(style: FilledButton.styleFrom(minimumSize: const Size(48, SiteTokens.control),
        shape: RoundedRectangleBorder(borderRadius: radius), textStyle: label)),
    outlinedButtonTheme: OutlinedButtonThemeData(style: OutlinedButton.styleFrom(minimumSize: const Size(48, SiteTokens.control),
        shape: RoundedRectangleBorder(borderRadius: radius), side: BorderSide(color: c.borderStrong), textStyle: label)),
    // 15.12.2026: buttons keep the app's font (a bare TextStyle fell back to Roboto).
    textButtonTheme: TextButtonThemeData(style: TextButton.styleFrom(textStyle: label)),
    navigationBarTheme: NavigationBarThemeData(backgroundColor: c.surface, indicatorColor: c.brandSoft, height: 68,
        labelTextStyle: WidgetStatePropertyAll(TextStyle(fontSize: 12, fontWeight: FontWeight.w700, color: c.text2))),
    chipTheme: ChipThemeData(backgroundColor: c.surface2, side: BorderSide.none, shape: const StadiumBorder()),
    dividerTheme: DividerThemeData(color: c.border, space: 1),
    snackBarTheme: SnackBarThemeData(behavior: SnackBarBehavior.floating, shape: RoundedRectangleBorder(borderRadius: radius)),
  );
}

extension SiteColorsX on BuildContext {
  SiteColors get c => Theme.of(this).extension<SiteColors>()!;
}
