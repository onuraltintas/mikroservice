import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// 15.12.2026: what the user chose on this phone — light, dark or the phone's own theme, and whether the intro was seen.
@immutable
class Prefs {
  const Prefs({this.theme = ThemeMode.system, this.introSeen = true, this.loaded = false});
  final ThemeMode theme;
  final bool introSeen;
  final bool loaded;
  Prefs copyWith({ThemeMode? theme, bool? introSeen, bool? loaded}) =>
      Prefs(theme: theme ?? this.theme, introSeen: introSeen ?? this.introSeen, loaded: loaded ?? this.loaded);
}

final prefsProvider = StateNotifierProvider<PrefsController, Prefs>((ref) => PrefsController());

class PrefsController extends StateNotifier<Prefs> {
  PrefsController() : super(const Prefs());
  static const _storage = FlutterSecureStorage();

  static ThemeMode themeOf(String? v) => switch (v) { 'light' => ThemeMode.light, 'dark' => ThemeMode.dark, _ => ThemeMode.system };
  static String nameOf(ThemeMode m) => switch (m) { ThemeMode.light => 'light', ThemeMode.dark => 'dark', _ => 'system' };

  Future<void> load() async {
    try {
      final theme = await _storage.read(key: 'theme');
      final intro = await _storage.read(key: 'introSeen');
      state = Prefs(theme: themeOf(theme), introSeen: intro == '1', loaded: true);
    } catch (_) {
      state = state.copyWith(loaded: true);
    }
  }

  Future<void> setTheme(ThemeMode m) async {
    state = state.copyWith(theme: m);
    try { await _storage.write(key: 'theme', value: nameOf(m)); } catch (_) {}
  }

  Future<void> markIntroSeen() async {
    state = state.copyWith(introSeen: true);
    try { await _storage.write(key: 'introSeen', value: '1'); } catch (_) {}
  }
}
