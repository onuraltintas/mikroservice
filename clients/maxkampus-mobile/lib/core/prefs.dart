import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import 'secure_cookies.dart';

/// The theme chosen on this phone. Light by default (as on maxkampus.com); dark or the phone's own setting by choice.
final themeModeProvider = StateNotifierProvider<ThemeModeController, ThemeMode>((ref) => ThemeModeController());

class ThemeModeController extends StateNotifier<ThemeMode> {
  ThemeModeController() : super(ThemeMode.light);

  Future<void> load() async {
    try {
      final name = await secureStorage.read(key: 'theme');
      if (mounted) state = ThemeMode.values.firstWhere((m) => m.name == name, orElse: () => ThemeMode.light);
    } catch (_) {}
  }

  Future<void> choose(ThemeMode mode) async {
    state = mode;
    try {
      await secureStorage.write(key: 'theme', value: mode.name);
    } catch (_) {}
  }
}
