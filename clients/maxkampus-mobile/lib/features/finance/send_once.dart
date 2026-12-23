import 'package:flutter/widgets.dart';

import '../../core/api.dart';

/// Sends a money record so that it is written once. When the answer is lost, the same request (with the same id) is kept
/// and only that can be sent again; the form stays closed until the server has answered.
mixin SendOnce<T extends StatefulWidget> on State<T> {
  Json? _waiting;
  bool busy = false, sent = false;
  String? error;

  /// The server may or may not have written the record.
  bool get uncertain => _waiting != null;
  bool get closed => busy || uncertain;

  Future<void> sendOnce(Json Function() request, Future<void> Function(Json) send) async {
    final body = _waiting ?? request();
    setState(() { busy = true; error = null; });
    try {
      await send(body);
      if (!mounted) return;
      setState(() { busy = false; sent = true; _waiting = null; });
      WidgetsBinding.instance.addPostFrameCallback((_) { if (mounted) Navigator.of(context).pop(true); });
    } catch (e) {
      if (!mounted) return;
      final refused = e is ApiError && e.status != null && e.status! < 500;
      setState(() {
        busy = false;
        _waiting = refused ? null : body;
        error = refused ? e.message : 'Yanıt alınamadı; kayıt yapılmış olabilir. Tekrar gönderin: aynı kayıt ikinci kez yazılmaz.';
      });
    }
  }
}
