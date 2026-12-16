import 'package:flutter_test/flutter_test.dart';
import 'package:site_management_mobile/features/manage/debtor_files.dart';

void main() {
  final people = [
    {'key': '1', 'name': 'İrem Işık', 'units': ['A / 1'], 'unitIds': ['u1']},
    {'key': '2', 'name': 'Hasan Çelik', 'units': ['A / 1', 'B / 4'], 'unitIds': ['u1', 'u2']},
  ];
  List<String> keys(List<Map<String, dynamic>> list) => [for (final d in list) d['key'] as String];

  test('search finds a name in Turkish letters or a flat', () {
    expect(keys(filterDebtors(people, query: 'irem')), ['1']);
    expect(keys(filterDebtors(people, query: 'IŞIK')), ['1']);
    expect(keys(filterDebtors(people, query: 'b / 4')), ['2']);
    expect(filterDebtors(people), hasLength(2));
  });

  test('a flat gives only its own debtors', () {
    expect(keys(filterDebtors(people, unitId: 'u2')), ['2']);
    expect(keys(filterDebtors(people, unitId: 'u1')), ['1', '2']);
    expect(filterDebtors(people, unitId: 'u9'), isEmpty);
  });
}
