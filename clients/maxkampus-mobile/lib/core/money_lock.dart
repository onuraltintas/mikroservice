import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:flutter/services.dart';
import 'package:flutter/widgets.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:local_auth/local_auth.dart';
import 'package:local_auth_android/local_auth_android.dart';

import 'secure_cookies.dart';
import 'session.dart';

/// The phone's own lock: fingerprint, face or the screen PIN.
abstract class PhoneLock {
  /// False on a phone without a screen lock: there is nothing to ask for.
  Future<bool> available();
  Future<bool> authenticate(String reason);
}

class DevicePhoneLock implements PhoneLock {
  const DevicePhoneLock();
  @override
  Future<bool> available() async {
    try {
      return await LocalAuthentication().isDeviceSupported();
    } on MissingPluginException {
      return false;
    } catch (_) {
      return true;
    }
  }

  @override
  Future<bool> authenticate(String reason) async {
    try {
      return await LocalAuthentication().authenticate(localizedReason: reason, persistAcrossBackgrounding: true,
          authMessages: const [AndroidAuthMessages(signInTitle: 'maxkampüs', signInHint: '', cancelButton: 'Vazgeç')]);
    } catch (_) {
      return false;
    }
  }
}

final phoneLockProvider = Provider<PhoneLock>((ref) => const DevicePhoneLock());

@immutable
class MoneyLockState {
  const MoneyLockState({this.loaded = false, this.on = true, this.open = false});

  /// [on]: the setting of this phone. [open]: unlocked for now.
  final bool loaded, on, open;
  bool get locked => !loaded || on && !open;
}

/// Mobil personel planı M6 (karar M-K5): the owner's money pages open with the phone's lock; the setting can be turned off.
final moneyLockProvider = StateNotifierProvider<MoneyLock, MoneyLockState>((ref) {
  final lock = MoneyLock(ref.read(phoneLockProvider));
  ref.listen(sessionProvider.select((s) => s.account?.id), (_, _) => lock.close());
  return lock;
});

class MoneyLock extends StateNotifier<MoneyLockState> with WidgetsBindingObserver {
  MoneyLock(this._phone, {DateTime Function()? now}) : _now = now ?? DateTime.now, super(const MoneyLockState()) {
    WidgetsBinding.instance.addObserver(this);
    _load();
  }
  static const _key = 'money-lock';

  /// Long enough to look something up in another app.
  static const grace = Duration(minutes: 1);
  final PhoneLock _phone;
  final DateTime Function() _now;
  DateTime? _leftAt;
  Future<bool>? _asking;

  Future<void> _load() async {
    var on = true;
    try {
      on = await secureStorage.read(key: _key) != 'off';
    } catch (_) {}
    if (mounted) state = MoneyLockState(loaded: true, on: on, open: state.open);
  }

  void close() { if (state.open) state = MoneyLockState(loaded: state.loaded, on: state.on); }

  /// Asks once, however many pages want it.
  Future<bool> unlock() => _asking ??= _ask('Para bilgilerini görmek için kilidi açın').whenComplete(() => _asking = null);

  Future<bool> _ask(String reason) async {
    final ok = !await _phone.available() || await _phone.authenticate(reason);
    if (ok && mounted) state = MoneyLockState(loaded: state.loaded, on: state.on, open: true);
    return ok;
  }

  /// Turning it off needs the lock itself. Returns why it did not change, or null.
  Future<String?> set(bool on) async {
    if (on && !await _phone.available()) return 'Telefonunuzda ekran kilidi yok. Önce telefonun ayarlarından bir kilit belirleyin.';
    if (!on && !await _ask('Kilidi kapatmak için doğrulayın')) return 'Doğrulanmadığı için kilit açık kaldı.';
    if (!mounted) return null;
    state = MoneyLockState(loaded: true, on: on, open: true);
    try {
      await secureStorage.write(key: _key, value: on ? 'on' : 'off');
    } catch (_) {}
    return null;
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    if (state == AppLifecycleState.paused) _leftAt ??= _now();
    if (state != AppLifecycleState.resumed) return;
    if (_leftAt case final left? when _now().difference(left) >= grace) close();
    _leftAt = null;
  }

  @override
  void dispose() {
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }
}
