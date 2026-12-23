import 'package:flutter/material.dart';

import '../../app/theme.dart';
import '../guardian/guardian_api.dart' show turkishKey;
import '../messages/message_api.dart' show Student;

/// A list to pick a student from, with a search field when it is long.
class StudentPicker extends StatefulWidget {
  const StudentPicker({super.key, required this.students, required this.onPick});
  final List<Student> students;
  final ValueChanged<Student> onPick;
  @override
  State<StudentPicker> createState() => _StudentPickerState();
}

class _StudentPickerState extends State<StudentPicker> {
  static const _shown = 30;
  String _search = '';

  @override
  Widget build(BuildContext context) {
    final muted = TextStyle(color: context.colors.text2), wanted = turkishKey(_search.trim());
    final found = [for (final s in widget.students) if (turkishKey(s.name).contains(wanted)) s];
    return Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
      if (widget.students.length > 8) Padding(padding: const EdgeInsets.only(bottom: 8), child: TextField(onChanged: (t) => setState(() => _search = t),
          decoration: const InputDecoration(labelText: 'Öğrenci ara', prefixIcon: Icon(Icons.search_rounded)))),
      for (final s in found.take(_shown)) ListTile(minTileHeight: 48, title: Text(s.name), trailing: const Icon(Icons.chevron_right_rounded), onTap: () => widget.onPick(s)),
      if (found.isEmpty) Text('Bu adla öğrenci bulunamadı.', style: muted),
      if (found.length > _shown) Text('${found.length - _shown} öğrenci daha var; adını yazarak arayın.', style: muted),
    ]);
  }
}
