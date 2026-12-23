import 'dart:io';

import 'package:firebase_app_check/firebase_app_check.dart';
import 'package:flutter_test/flutter_test.dart';
import 'package:maxkampus_mobile/app/router.dart';
import 'package:maxkampus_mobile/core/api.dart';
import 'package:maxkampus_mobile/core/app_check.dart';
import 'package:maxkampus_mobile/core/push.dart';
import 'package:maxkampus_mobile/core/session.dart';
import 'package:maxkampus_mobile/core/view.dart';
import 'package:maxkampus_mobile/features/guardian/guardian_api.dart';
import 'package:maxkampus_mobile/features/messages/message_api.dart';

import 'helpers.dart';

const _role = 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role';

void main() {
  test('guardian and staff tokens open the app, others do not', () {
    Set<UserRole>? roles(Object role) => Account.fromToken(makeJwt({'sub': 'u-1', _role: role}))?.roles;
    expect(roles(['CourseGuardian', 'CourseTeacher']), {UserRole.guardian, UserRole.staff});
    expect(roles('CourseTeacher'), {UserRole.staff});
    expect(roles('CourseInstitutionOwner'), {UserRole.staff});
    expect(roles('CourseStudent'), isEmpty);
    // A maxkoç parent or teacher has no pages here.
    expect(roles(['Parent', 'Teacher']), isEmpty);
  });

  test('a saved account survives the update that added staff roles', () {
    expect(Account.fromJson({'id': 'g', 'role': 'guardian'})?.roles, {UserRole.guardian});
    const both = Account(id: 'b', firstName: '', lastName: '', email: '', roles: {UserRole.guardian, UserRole.staff});
    expect(Account.fromJson(both.toJson())?.roles, both.roles);
    expect(Account.fromJson({'id': 'x', 'role': null}), isNull);
  });

  test('the view follows the roles, the institutions and the choice', () {
    Account account(Set<UserRole> roles) => Account(id: 'u', firstName: '', lastName: '', email: '', roles: roles);
    final staff = account({UserRole.staff}), both = account({UserRole.staff, UserRole.guardian});
    final workspaces = Workspace.list([
      {'id': 'w-1', 'name': 'Işık Kurs', 'type': 'Institution', 'role': 'Teacher', 'isReadOnly': true},
      {'id': 'w-2', 'name': 'Deniz Ak', 'type': 'IndependentTeacher', 'role': 'Owner', 'isReadOnly': false},
      {'id': 'w-3', 'name': 'Öğrenci olduğum', 'type': 'Institution', 'role': 'Student'},
    ]);
    expect(workspaces.map((w) => (w.id, w.roleLabel, w.readOnly)), [('w-1', 'Öğretmen', true), ('w-2', 'Bağımsız öğretmen', false)]);

    expect(resolveView(account({UserRole.guardian}), const StaffState()).view, AppView.guardian);
    expect(resolveView(staff, const StaffState()).status, ViewStatus.loading);
    // Another user's list is never used.
    expect(resolveView(staff, StaffState(userId: 'other', workspaces: workspaces)).status, ViewStatus.loading);
    expect(resolveView(staff, StaffState(userId: 'u', workspaces: workspaces)).view, AppView.teacher);
    expect(resolveView(staff, StaffState(userId: 'u', workspaces: workspaces, choice: 'w-2')).view, AppView.owner);
    // The chosen institution removed this teacher.
    expect(resolveView(staff, StaffState(userId: 'u', workspaces: workspaces, choice: 'gone')).workspace?.id, 'w-1');
    expect(resolveView(staff, const StaffState(userId: 'u', workspaces: [])).status, ViewStatus.noWorkspace);
    expect(resolveView(staff, const StaffState(userId: 'u', error: 'x')).status, ViewStatus.failed);

    expect(resolveView(both, StaffState(userId: 'u', workspaces: workspaces)).isGuardian, isTrue);
    expect(resolveView(both, StaffState(userId: 'u', workspaces: workspaces, choice: 'w-1')).view, AppView.teacher);
    expect(resolveView(both, const StaffState(userId: 'u', error: 'x')).isGuardian, isTrue);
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

  test('a student who signs in here is signed out with an explanation', () async {
    final env = createApi();
    final session = SessionController(env.api);
    env.adapter
      ..respondJson(Api.loginPath, {'accessToken': makeJwt({'sub': 's-1', _role: 'CourseStudent'})})
      ..respondJson(Api.revokePath, {});
    await expectLater(session.signIn('ogrenci@example.com', 'secret'), throwsA(isA<ApiError>().having((e) => e.message, 'message', contains('veliler, öğretmenler'))));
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
    expect(noticeTarget(AppView.guardian, messageType, id), '/mesajlar/$id');
    expect(noticeTarget(AppView.guardian, messageType, '../x'), '/mesajlar');
    expect(noticeTarget(AppView.guardian, 'CourseManagement.GuardianAnnouncement', id), '/duyurular');
    expect(noticeTarget(AppView.guardian, 'CourseManagement.GuardianAssignmentReviewed', id), '/cocuklar');
    expect(noticeTarget(AppView.guardian, 'CourseManagement.AssignmentSubmitted', id), isNull);
    expect(noticeTarget(null, messageType, id), isNull);
    expect(noticeTarget(AppView.teacher, messageType, id), '/mesajlar/$id');
    expect(noticeTarget(AppView.teacher, submittedType, id), '/odev/$id');
    expect(noticeTarget(AppView.owner, attendanceType, '$id/$id/2026-12-23'), '/ders/$id?gun=2026-12-23');
    for (final bad in [null, id, '$id/x/2026-12-23', '$id/$id/../ben']) { expect(noticeTarget(AppView.teacher, attendanceType, bad), isNull); }
    const teacherAndGuardian = ViewState(ViewStatus.ready, view: AppView.teacher, canBeGuardian: true);
    expect(viewForNotice(teacherAndGuardian, 'CourseManagement.GuardianAbsence'), AppView.guardian);
    expect(viewForNotice(teacherAndGuardian, messageType), AppView.teacher);
    expect(viewForNotice(const ViewState(ViewStatus.ready, view: AppView.teacher), 'CourseManagement.GuardianAbsence'), AppView.teacher);
  });

  test('redirects keep each view on its own pages', () {
    const guardian = SessionState(SessionStatus.signedIn, account: Account(id: 'g', firstName: '', lastName: '', email: '', roles: {UserRole.guardian}));
    const asGuardian = ViewState(ViewStatus.ready, view: AppView.guardian), asTeacher = ViewState(ViewStatus.ready, view: AppView.teacher);
    expect(redirectFor(guardian, asGuardian, '/cocuklar'), isNull);
    expect(redirectFor(guardian, asGuardian, '/cocuklar/abc'), isNull);
    expect(redirectFor(guardian, asGuardian, '/mesajlar/abc'), isNull);
    expect(redirectFor(guardian, asGuardian, '/bildirim-tercihleri'), isNull);
    expect(redirectFor(guardian, asGuardian, '/giris'), '/cocuklar');
    expect(redirectFor(const SessionState(SessionStatus.signedOut), asGuardian, '/cocuklar'), '/giris');
    expect(redirectFor(guardian, asGuardian, '/cocuklar', updateRequired: true), '/guncelle');
    expect(redirectFor(guardian, asTeacher, '/bugun'), isNull);
    expect(redirectFor(guardian, asTeacher, '/cocuklar/abc'), '/bugun');
    expect(redirectFor(guardian, asTeacher, '/giderler'), '/bugun');
    expect(redirectFor(guardian, const ViewState(ViewStatus.ready, view: AppView.owner), '/giris'), '/ozet');
    expect(redirectFor(guardian, const ViewState(ViewStatus.loading), '/giris'), '/acilis');
    expect(redirectFor(guardian, const ViewState(ViewStatus.noWorkspace), '/bugun'), '/kurum-yok');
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
