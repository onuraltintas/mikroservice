# ai-service işçileri (ADR-005 A3)

GPU sunucusunda, modellerin yanında çalışan üç yardımcı servis. ai_teach projesinden taşındı; tel adları (Türkçe JSON
alanları) aynı kaldı, onları yalnız `Ai.Application/AiWorkers.cs` bilir. Başka hiçbir servis bu işçilere doğrudan
bağlanmaz; herkes ai-service'in `/internal/ai/v1` uçlarını kullanır.

| Klasör | İş | Port | ai-service ucu |
|---|---|---|---|
| `arama/` | Türkçe gömme (turkish-e5-large) + BM25 + Qdrant; belge parçalama ve indeks | 8011 | `/embeddings`, `/search`, `/index/documents` |
| `donusum/` | PDF ve Office belgelerini Markdown'a çevirir (Docling), formül ve tablo denetimi | 8010 | `/convert` |
| `ses/` | Türkçe seslendirme (Piper, iki ses) | 8012 | `/speech` |

Kurulum: `infrastructure/gpu/docker-compose.gpu.yml` ve `docs/AI_GPU_SERVER_KURULUM.md`.

Testler (`arama/tests`, `donusum/tests`) PyTorch ve Docling ister; GPU sunucusunda imajın içinde çalıştırılır:
`docker compose -f docker-compose.gpu.yml run --rm arama python -m pytest tests`. CI'da çalışmazlar.

İndeks türetilmiş veridir: silinirse yayımlanmış içerikten yeniden kurulur. Vektörler PostgreSQL'e yazılmaz.
