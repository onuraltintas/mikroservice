import 'package:flutter/material.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:go_router/go_router.dart';
import 'package:site_management_mobile/ui/widgets.dart';

void main() {
  late int calls;
  late bool fail;
  late GoRouter router;

  setUp(() { calls = 0; fail = false; });

  Future<void> open(WidgetTester tester, {bool refresh = true}) async {
    router = GoRouter(routes: [
      GoRoute(path: '/daire', builder: (_, __) => const Scaffold(body: Text('daire'))),
      ShellRoute(builder: (_, __, child) => Scaffold(body: child), routes: [
        GoRoute(path: '/', builder: (_, __) => Loader<int>(
          refreshOnReturn: refresh,
          load: () async {
            await Future<void>.delayed(const Duration(milliseconds: 50));
            if (fail) throw Exception('offline');
            return ++calls;
          },
          builder: (_, v, __) => ListView(children: [Text('bakiye $v')]),
        )),
        GoRoute(path: '/borclular', builder: (_, __) => const Text('borclular')),
      ]),
    ]);
    addTearDown(router.dispose);
    await tester.pumpWidget(MaterialApp.router(routerConfig: router));
    await tester.pumpAndSettle();
    expect(find.text('bakiye 1'), findsOneWidget);
  }

  for (final path in ['/borclular', '/daire']) {
    testWidgets('coming back from $path loads the figures again and keeps the old ones meanwhile', (tester) async {
      await open(tester);
      router.push(path);
      await tester.pumpAndSettle();
      expect(calls, 1);
      router.pop();
      await tester.pump();
      await tester.pump(const Duration(milliseconds: 10));
      expect(find.byType(CircularProgressIndicator), findsNothing);
      await tester.pumpAndSettle();
      expect(find.text('bakiye 2'), findsOneWidget);
      expect(calls, 2);
    });
  }

  testWidgets('a failed refresh on return keeps the old figures', (tester) async {
    await open(tester);
    router.push('/daire');
    await tester.pumpAndSettle();
    fail = true;
    router.pop();
    await tester.pumpAndSettle();
    expect(find.text('bakiye 1'), findsOneWidget);
  });

  testWidgets('the app coming to the front refreshes, but not within a minute of the last load', (tester) async {
    await open(tester);
    void toFront() {
      for (final s in [AppLifecycleState.inactive, AppLifecycleState.hidden, AppLifecycleState.paused,
        AppLifecycleState.hidden, AppLifecycleState.inactive, AppLifecycleState.resumed]) {
        tester.binding.handleAppLifecycleStateChanged(s);
      }
    }
    toFront();
    await tester.pumpAndSettle();
    expect(calls, 1);
    loaderNow = () => DateTime.now().add(const Duration(minutes: 2));
    addTearDown(() => loaderNow = DateTime.now);
    toFront();
    await tester.pumpAndSettle();
    expect(find.text('bakiye 2'), findsOneWidget);
  });

  testWidgets('other screens do not refresh by themselves', (tester) async {
    await open(tester, refresh: false);
    router.push('/daire');
    await tester.pumpAndSettle();
    router.pop();
    await tester.pumpAndSettle();
    expect(calls, 1);
  });
}
