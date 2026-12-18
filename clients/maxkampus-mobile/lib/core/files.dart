import 'dart:io';
import 'dart:typed_data';

import 'package:file_selector/file_selector.dart' hide XFile;
import 'package:flutter_riverpod/flutter_riverpod.dart';
import 'package:image_picker/image_picker.dart';
import 'package:open_filex/open_filex.dart';
import 'package:path_provider/path_provider.dart';

class PickedWork {
  const PickedWork(this.name, this.bytes, {this.fromCamera = false});
  final String name;
  final Uint8List bytes;
  final bool fromCamera;
}

/// Camera, gallery and file choice. Throws PlatformException when the phone refuses.
class WorkPicker {
  const WorkPicker();
  static const _side = 2400.0, _quality = 85;

  Future<List<PickedWork>> camera() async {
    final x = await ImagePicker().pickImage(source: ImageSource.camera, maxWidth: _side, maxHeight: _side, imageQuality: _quality);
    return x == null ? const [] : [PickedWork(x.name, await x.readAsBytes(), fromCamera: true)];
  }

  /// One photo from the gallery; re-encoded as JPEG, so it is named like a camera photo.
  Future<List<PickedWork>> gallery() async {
    final x = await ImagePicker().pickImage(source: ImageSource.gallery, maxWidth: _side, maxHeight: _side, imageQuality: _quality);
    return x == null ? const [] : [PickedWork(x.name, await x.readAsBytes(), fromCamera: true)];
  }

  Future<List<PickedWork>> files() async {
    final chosen = await openFiles(acceptedTypeGroups: const [XTypeGroup(label: 'PDF ve resimler', extensions: ['pdf', 'jpg', 'jpeg', 'png'],
        mimeTypes: ['application/pdf', 'image/jpeg', 'image/png'])]);
    return [for (final f in chosen) PickedWork(f.name, await f.readAsBytes())];
  }

  /// Android may close the app while the camera is open; the photo is then handed over at the next start.
  Future<List<PickedWork>> lost() async {
    if (!Platform.isAndroid) return const [];
    final r = await ImagePicker().retrieveLostData();
    return [for (final x in r.files ?? const <XFile>[]) PickedWork(x.name, await x.readAsBytes(), fromCamera: true)];
  }
}

Future<Directory> openedFilesFolder() async => Directory('${(await getTemporaryDirectory()).path}${Platform.pathSeparator}acilan-dosyalar');

/// Saves a downloaded file for a moment and shows it in the phone's own viewer; returns false when no app can open it.
class FileOpener {
  const FileOpener();
  Future<bool> open(String name, String contentType, Uint8List bytes) async {
    final folder = await openedFilesFolder();
    await folder.create(recursive: true);
    final safe = name.replaceAll(RegExp(r'[\\/:*?"<>|\x00-\x1f]'), '_').replaceFirst(RegExp(r'^\.+'), '');
    final file = File('${folder.path}${Platform.pathSeparator}${safe.isEmpty ? 'dosya' : safe}');
    await file.writeAsBytes(bytes, flush: true);
    return (await OpenFilex.open(file.path, type: contentType)).type == ResultType.done;
  }
}

final workPickerProvider = Provider<WorkPicker>((ref) => const WorkPicker());
final fileOpenerProvider = Provider<FileOpener>((ref) => const FileOpener());
