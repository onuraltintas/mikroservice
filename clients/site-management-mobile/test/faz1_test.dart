import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/core/push.dart';

/// 15.12.2026 (mobil Faz 1): notifications ring in the channel the server names.
void main() {
  test('five channels, each with a Turkish name', () {
    expect(Push.channels.map((c) => c.$1), ['odemeler', 'yonetim', 'talepler', 'duyurular', 'kapi']);
    expect(Push.channels.every((c) => c.$2.isNotEmpty && c.$3.isNotEmpty), isTrue);
  });
  test('the server channel is used; an unknown or missing one goes to Yönetim', () {
    expect(Push.channelFor({'channel': 'odemeler'}), 'odemeler');
    expect(Push.channelFor({'channel': 'kapi'}), 'kapi');
    expect(Push.channelFor({'channel': 'baska'}), 'yonetim');
    expect(Push.channelFor({}), 'yonetim');
  });
}
