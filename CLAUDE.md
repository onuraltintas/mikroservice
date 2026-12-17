# EduPlatform Mikroservis Monorepo (`EduPlatform.sln`)

## Mimari Yapı
- **Backend (`services/` — .NET / EF Core / PostgreSQL-Npgsql / Minimal API & Clean Architecture):**
  - `api-gateway`, `identity-service`, `billing-service`, `payment-service`, `notification-service`
  - `coaching-service`, `content-service`, `course-management-service` (MaxKampüs), `curriculum-service`, `learning-service`, `speed-reading-service`, `ai-service`
  - `site-management-service` (Site Takip), `site-service`
- **Frontend & Mobil (`clients/`):**
  - Angular web uygulamaları: `admin-panel`, `course-management`, `site-management`, `speed-reading`, `shared`
  - Mobil (Flutter): `site-management-mobile`, `coaching-mobile` (maxkoç öğrenci ve veli)
- **Testler (`tests/`):** `Unit`, `Integration`, `E2E`, `Shared.IntegrationTests`
- **Referans dokümanlar:** `PROJECT_STRUCTURE.md`, `ENV_CONFIG.md`, `IMPLEMENTATION_PLAN.md`

## Geliştirme & Güvenlik Kuralları
- **Dil:** Kullanıcıya görünen tüm UI metinleri ve hata mesajları **Türkçe**; kod içi yorumlar kısa ve İngilizce.
- **Kod stili:** Mevcut dosya düzenini koru (file-scoped namespaces, Application contracts için `record`, mevcut satır sonu formatı CRLF/LF).
- **Dokunulmayacaklar:** Açıkça istenmedikçe `content-packs/`, `.env` ve `docker-compose.*.production.yml` dosyalarını değiştirme.
- **Gürültüyü atla:** Kök dizindeki geçici `.uitest-*.txt` dosyalarını okuma/tarama; gereksiz token yakma.
- **Git güvenliği:** Kullanıcı onayı olmadan `git push`, `git reset --hard` veya branch silme yapma.

## Doğrulama (Her Değişiklik Sonrası)
- Backend değişikliğinde sadece ilgili servis/test projesini derleyip test et:
  `dotnet build` ve `dotnet test <TestProjesi> --filter "FullyQualifiedName~<ServisAdi>"`
- Frontend değişikliğinde ilgili `clients/<uygulama>` altında build/test doğrula.

## Hesaplar & Bilgisayarlar Arası Süreklilik
- Oturum başında gerekirse `git status`, `git diff` ve `git log -5` ile kaldığın yeri kontrol et.
- Ürün kararları ve müşteri/kurum bilgileri için ortak hafıza kasasına (`D:\Calismalar\Beynim` / Linux: `/home/onur/Projects/Beynim`) başvur.
