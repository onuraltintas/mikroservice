import 'package:flutter/material.dart';
import 'package:flutter_riverpod/flutter_riverpod.dart';

import '../../core/money_lock.dart';
import '../../ui/widgets.dart';

/// Shows [child] only after the phone's lock. A page locked while open keeps what was typed in it.
class MoneyGate extends ConsumerStatefulWidget {
  const MoneyGate({super.key, required this.child});
  final Widget child;
  @override
  ConsumerState<MoneyGate> createState() => _MoneyGateState();
}

class _MoneyGateState extends ConsumerState<MoneyGate> {
  bool _opened = false;

  @override
  void initState() {
    super.initState();
    ref.listenManual(moneyLockProvider, (_, next) {
      if (!next.loaded || !next.locked) return;
      WidgetsBinding.instance.addPostFrameCallback((_) {
        // A page under another one waits: the one on top asks.
        if (!mounted || ModalRoute.of(context)?.isCurrent == false) return;
        FocusManager.instance.primaryFocus?.unfocus();
        ref.read(moneyLockProvider.notifier).unlock();
      });
    }, fireImmediately: true);
  }

  @override
  Widget build(BuildContext context) {
    final lock = ref.watch(moneyLockProvider);
    if (!lock.locked) _opened = true;
    return Stack(fit: StackFit.expand, children: [
      if (_opened) Offstage(offstage: lock.locked, child: TickerMode(enabled: !lock.locked, child: widget.child)),
      if (lock.locked) lock.loaded ? StateMessage(icon: Icons.lock_outline_rounded, title: 'Para bilgileri kilitli',
          text: 'Görmek için telefonunuzun kilidini kullanın. Bu ayarı Ben bölümünden kapatabilirsiniz.',
          action: 'Kilidi aç', onAction: () => ref.read(moneyLockProvider.notifier).unlock()) : const SizedBox.shrink(),
    ]);
  }
}
