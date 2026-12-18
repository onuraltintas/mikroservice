import 'dart:io';

import 'package:firebase_app_check/firebase_app_check.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/app/router.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/app_check.dart';
import 'package:maxkampus_mobile/core/push.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/features/messages/message_api.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

void main() {
  test('only a course guardian token opens the app', () {
    expect(Account.fromToken(makeJwt({'sub': 'g-1', _role: ['CourseGuardian', 'CourseTeacher']}))?.role, UserRole.guardian);
    expect(Account.fromToken(makeJwt({'sub': 't-1', _role: 'CourseTeacher'}))?.role, isNull);
    // A maxkoç parent is not a maxkampüs guardian.
    expect(Account.fromToken(makeJwt({'sub': 'p-1', 'role': 'Parent'}))?.role, isNull);
  });

  test('the session uses the maxkampüs cookie and auth paths', () async {
    final env = createApi();
    expect(await env.api.hasSession(), isFalse);
    // Another product's cookie does not count.
    await env.cookies.saveFromResponse(Uri.parse('$baseUrl/api/auth/refresh-token'), [Cookie('eduplatform_refresh', 'x')..path = '/api/auth']);
    expect(await env.api.hasSession(), isFalse);
    await env.cookies.saveFromResponse(Uri.parse('$baseUrl${Api.refreshPath}'),
        [Cookie(Api.refreshCookie, 'r-1')..path = Api.authBase]);
    expect(await env.api.hasSession(), isTrue);

    env.adapter.respondJson(Api.refreshPath, {'accessToken': makeJwt({'sub': 'g-1', _role: 'CourseGuardian'})});
    expect(await env.api.renew(), Renewal.ok);
    await env.api.signOut();
    expect(env.adapter.requests.map((r) => r.path), containsAllInOrder([Api.refreshPath, Api.revokePath]));
  });

  test('the sign-in carries the app proof and the MFA step uses the maxkampüs path', () async {
    final env = createApi();
    final session = SessionController(env.api);
    env.adapter.respondJson(Api.loginPath, {'requiresMfa': true, 'mfaChallengeToken': 'ch-1'});
    expect(await session.signIn('veli@example.com', 'secret'), isA<NeedsCode>());
    expect(env.adapter.requests.single.headers['X-Firebase-AppCheck'], 'app-check-token');

    env.adapter.respondJson(Api.mfaPath, {'accessToken': makeJwt({'sub': 'g-1', 'given_name': 'Ayşe', _role: 'CourseGuardian'})});
    await session.verifyCode('ch-1', '123456');
    expect(session.state.status, SessionStatus.signedIn);
    expect(session.state.account?.firstName, 'Ayşe');
  });

  test('a teacher who signs in here is signed out with a pointer to the website', () async {
    final env = createApi();
    final session = SessionController(env.api);
    env.adapter
      ..respondJson(Api.loginPath, {'accessToken': makeJwt({'sub': 't-1', _role: 'CourseTeacher'})})
      ..respondJson(Api.revokePath, {});
    await expectLater(session.signIn('ogretmen@example.com', 'secret'), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('maxkampus.com'))));
    expect(env.adapter.requests.map((r) => r.path), contains(Api.revokePath));
  });

  test('store builds prove themselves with Play Integrity; test APKs with a registered debug token', () {
    expect(AppCheck.androidProvider(debugMode: false, debugToken: ''), isA<AndroidPlayIntegrityProvider>());
    final apk = AppCheck.androidProvider(debugMode: false, debugToken: 'kayitli-token');
    expect(apk, isA<AndroidDebugProvider>());
    expect((apk as AndroidDebugProvider).debugToken, 'kayitli-token');
    expect((AppCheck.androidProvider(debugMode: true, debugToken: '') as AndroidDebugProvider).debugToken, isNull);
  });

  test('notices lead to the right page', () {
    const id = '0b7a6c3e-6d1f-4f43-9c4e-2a1f5b3c9d10';
    expect(noticeTarget(UserRole.guardian, messageType, id), '/mesajlar/$id');
    expect(noticeTarget(UserRole.guardian, messageType, '../x'), '/mesajlar');
    expect(noticeTarget(UserRole.guardian, 'CourseManagement.GuardianAnnouncement', id), '/duyurular');
    expect(noticeTarget(UserRole.guardian, 'CourseManagement.GuardianAssignmentReviewed', id), '/cocuklar');
    expect(noticeTarget(UserRole.guardian, 'CourseManagement.AssignmentSubmitted', id), isNull);
    expect(noticeTarget(null, messageType, id), isNull);
  });

  test('redirects keep a guardian on the guardian pages', () {
    const guardian = SessionState(SessionStatus.signedIn, account: Account(id: 'g', firstName: '', lastName: '', email: '', role: UserRole.guardian));
    expect(redirectFor(guardian, '/cocuklar'), isNull);
    expect(redirectFor(guardian, '/cocuklar/abc'), isNull);
    expect(redirectFor(guardian, '/mesajlar/abc'), isNull);
    expect(redirectFor(guardian, '/bildirim-tercihleri'), isNull);
    expect(redirectFor(guardian, '/giris'), '/cocuklar');
    expect(redirectFor(const SessionState(SessionStatus.signedOut), '/cocuklar'), '/giris');
    expect(redirectFor(guardian, '/cocuklar', updateRequired: true), '/guncelle');
  });

  test('Turkish formats', () {
    expect(money(1250.5), '1.250,50 ₺');
    expect(money(0), '0,00 ₺');
    expect(money(-12), '-12,00 ₺');
    expect(attendanceSummary(['Absent', 'Present', 'Present', 'Late']), 'Geldi 2 · Geç geldi 1 · Gelmedi 1');
    final sorted = ['Zeynep', 'Çağla', 'Can', 'İrem', 'Ilgaz', 'Şule', 'Selin']..sort((a, b) => turkishKey(a).compareTo(turkishKey(b)));
    expect(sorted, ['Can', 'Çağla', 'Ilgaz', 'İrem', 'Selin', 'Şule', 'Zeynep']);
    expect(lessonTime(DateTime.utc(2030, 1, 4, 11), DateTime.utc(2030, 1, 4, 12)), '4 Ocak Cuma, 14:00–15:00');
  });

  test('files are checked before sending', () {
    expect(fileCheck('karne.pdf', 1000), isNull);
    expect(fileCheck('foto.JPG', 1000), isNull);
    expect(fileCheck('odev.docx', 1000), contains('PDF, JPG veya PNG'));
    expect(fileCheck('buyuk.png', maxFileBytes + 1), contains('10 MB'));
    expect(uploadContentType('a.pdf'), 'application/pdf');
    expect(uploadContentType('a.jpeg'), 'image/jpeg');
    expect(fileLabel('a.pdf', 240 * 1024), 'a.pdf · 240 KB');
    expect(fileLabel('a.pdf', 3 * 1024 * 1024 ~/ 2), 'a.pdf · 1,5 MB');
    expect(RegExp(r'^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$').hasMatch(newId()), isTrue);
    expect(messageProblem(const ApiError('x', status: 400, code: 'Message.RateLimited')), contains('60 mesaj'));
    expect(messageProblem(const ApiError('x', status: 413)), 'Dosya en fazla 10 MB olabilir.');
  });
}
