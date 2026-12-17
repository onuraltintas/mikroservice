import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';

import '../../core/config.dart';
import '../../ui/widgets.dart';

/// Stands in for a tab whose screen is built in a later phase of docs/MAXKOC_MOBIL_PLANI.md.
class ComingScreen extends StatelessWidget {
  const ComingScreen({super.key, required this.icon, required this.title});
  final IconData icon;
  final String title;
  @override
  Widget build(BuildContext context) => StateMessage(icon: icon, title: '$title hazırlanıyor',
      text: 'Bu bölüm uygulamaya yakında gelecek. Şimdilik web sitesinden kullanabilirsin.', action: 'Web sitesini aç',
      onAction: () => launchUrl(Uri.parse(AppConfig.webBaseUrl), mode: LaunchMode.externalApplication));
}
