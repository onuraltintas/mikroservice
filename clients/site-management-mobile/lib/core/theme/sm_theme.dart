import 'package:flutter/material.dart';

/// Web uygulamasıyla %100 ortak Zümrüt & Petrol (Deep Teal) tasarım sistemi.
class SmColors {
  // Light
  static const brandLight = Color(0xFF0F766E);
  static const brand2Light = Color(0xFF0D9488);
  static const brandSoftLight = Color(0xFFCCFBF1);
  static const accentLight = Color(0xFF0284C7);
  static const pageLight = Color(0xFFF1F5F9);
  static const surfaceLight = Color(0xFFFFFFFF);
  static const borderLight = Color(0xFFE2E8F0);
  static const textLight = Color(0xFF090E1A);
  static const textMutedLight = Color(0xFF334155);

  // Dark
  static const brandDark = Color(0xFF2DD4BF);
  static const brand2Dark = Color(0xFF14B8A6);
  static const brandSoftDark = Color(0xFF134E4A);
  static const accentDark = Color(0xFF38BDF8);
  static const pageDark = Color(0xFF0B1120);
  static const surfaceDark = Color(0xFF162033);
  static const borderDark = Color(0xFF283548);
  static const textDark = Color(0xFFFFFFFF);
  static const textMutedDark = Color(0xFFE2E8F0);

  // Semantic
  static const success = Color(0xFF059669);
  static const successSoft = Color(0xFFD1FAE5);
  static const warning = Color(0xFFD97706);
  static const warningSoft = Color(0xFFFEF3C7);
  static const danger = Color(0xFFE11D48);
  static const dangerSoft = Color(0xFFFFE4E6);
}

class SmTheme {
  static ThemeData light() {
    final scheme = ColorScheme.fromSeed(
      seedColor: SmColors.brandLight,
      brightness: Brightness.light,
      primary: SmColors.brandLight,
      secondary: SmColors.accentLight,
      surface: SmColors.surfaceLight,
    );

    return ThemeData(
      useMaterial3: true,
      colorScheme: scheme,
      scaffoldBackgroundColor: SmColors.pageLight,
      appBarTheme: const AppBarTheme(
        backgroundColor: SmColors.surfaceLight,
        foregroundColor: SmColors.textLight,
        elevation: 0,
        scrolledUnderElevation: 2,
        centerTitle: false,
      ),
      cardTheme: CardThemeData(
        color: SmColors.surfaceLight,
        elevation: 2,
        shadowColor: const Color(0x180F766E),
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(18),
          side: const BorderSide(color: SmColors.borderLight),
        ),
      ),
      textTheme: const TextTheme(
        headlineMedium: TextStyle(fontSize: 24, fontWeight: FontWeight.w800, color: SmColors.textLight, letterSpacing: -0.4),
        titleLarge: TextStyle(fontSize: 18, fontWeight: FontWeight.w800, color: SmColors.textLight),
        titleMedium: TextStyle(fontSize: 16, fontWeight: FontWeight.w700, color: SmColors.textLight),
        bodyLarge: TextStyle(fontSize: 15, fontWeight: FontWeight.w500, color: SmColors.textLight),
        bodyMedium: TextStyle(fontSize: 14, fontWeight: FontWeight.w500, color: SmColors.textMutedLight),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          backgroundColor: SmColors.brandLight,
          foregroundColor: Colors.white,
          minimumSize: const Size(48, 48),
          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
          textStyle: const TextStyle(fontSize: 15, fontWeight: FontWeight.w700),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: SmColors.pageLight,
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: const BorderSide(color: SmColors.borderLight),
        ),
      ),
    );
  }

  static ThemeData dark() {
    final scheme = ColorScheme.fromSeed(
      seedColor: SmColors.brandDark,
      brightness: Brightness.dark,
      primary: SmColors.brandDark,
      secondary: SmColors.accentDark,
      surface: SmColors.surfaceDark,
    );

    return ThemeData(
      useMaterial3: true,
      colorScheme: scheme,
      scaffoldBackgroundColor: SmColors.pageDark,
      appBarTheme: const AppBarTheme(
        backgroundColor: SmColors.surfaceDark,
        foregroundColor: SmColors.textDark,
        elevation: 0,
        scrolledUnderElevation: 2,
        centerTitle: false,
      ),
      cardTheme: CardThemeData(
        color: SmColors.surfaceDark,
        elevation: 4,
        shadowColor: Colors.black54,
        shape: RoundedRectangleBorder(
          borderRadius: BorderRadius.circular(18),
          side: const BorderSide(color: SmColors.borderDark),
        ),
      ),
      textTheme: const TextTheme(
        headlineMedium: TextStyle(fontSize: 24, fontWeight: FontWeight.w800, color: SmColors.textDark, letterSpacing: -0.4),
        titleLarge: TextStyle(fontSize: 18, fontWeight: FontWeight.w800, color: SmColors.textDark),
        titleMedium: TextStyle(fontSize: 16, fontWeight: FontWeight.w700, color: SmColors.textDark),
        bodyLarge: TextStyle(fontSize: 15, fontWeight: FontWeight.w500, color: SmColors.textDark),
        bodyMedium: TextStyle(fontSize: 14, fontWeight: FontWeight.w500, color: SmColors.textMutedDark),
      ),
      filledButtonTheme: FilledButtonThemeData(
        style: FilledButton.styleFrom(
          backgroundColor: SmColors.brandDark,
          foregroundColor: const Color(0xFF042F2E),
          minimumSize: const Size(48, 48),
          shape: RoundedRectangleBorder(borderRadius: BorderRadius.circular(14)),
          textStyle: const TextStyle(fontSize: 15, fontWeight: FontWeight.w800),
        ),
      ),
      inputDecorationTheme: InputDecorationTheme(
        filled: true,
        fillColor: SmColors.pageDark,
        border: OutlineInputBorder(
          borderRadius: BorderRadius.circular(14),
          borderSide: const BorderSide(color: SmColors.borderDark),
        ),
      ),
    );
  }
}
