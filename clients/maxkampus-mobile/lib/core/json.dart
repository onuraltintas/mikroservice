// Small readers for JSON values; a missing or odd value becomes null instead of an error.
import 'api.dart';

int? asInt(dynamic v) => v is num ? v.toInt() : (v is String ? int.tryParse(v) : null);
double? asDouble(dynamic v) => v is num ? v.toDouble() : (v is String ? double.tryParse(v) : null);
String? asText(dynamic v) => v is String && v.trim().isNotEmpty ? v.trim() : null;
DateTime? asTime(dynamic v) => v is String ? DateTime.tryParse(v)?.toUtc() : null;
Json? asMap(dynamic v) => v is Map ? Map<String, dynamic>.from(v) : null;
List<Json> asMaps(dynamic v) => [for (final x in (v is List ? v : const [])) if (x is Map) Map<String, dynamic>.from(x)];

/// The inside of a `{success, data}` envelope.
Json dataOf(dynamic raw) => asMap(raw is Map && raw['data'] is Map ? raw['data'] : raw) ?? const {};

/// 62.5 -> '62,5'; at most two decimals.
String decimal(double v) {
  final fixed = v.toStringAsFixed(2).replaceFirst(RegExp(r'\.?0+$'), '');
  return (fixed == '-0' ? '0' : fixed).replaceFirst('.', ',');
}

/// Reads a number typed with a comma or a dot.
double? parseDecimal(String text) => double.tryParse(text.trim().replaceFirst(',', '.'));
