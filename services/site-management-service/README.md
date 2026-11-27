# Site Management Service (`site-management-service`)

Bağımsız .NET 10 multi-tenant site ve apartman yönetimi servisi. Mevcut `identity-service`, `billing-service`, `notification-service` ve `api-gateway` altyapısına diğer ürün servislerine dokunmadan entegre olur.

## Kapsam (Faz 0 — Altyapı & İskelet)
- 4 katmanlı Clean Architecture (`SiteManagement.Domain`, `SiteManagement.Application`, `SiteManagement.Infrastructure`, `SiteManagement.API`).
- Kendi PostgreSQL veritabanı (`site_management`, lokal port `5436`), MassTransit + EF Core Outbox.
- Tek apartmandan büyük rezidansa ölçeklenebilir veri modeli (`Property` → `Block` → `Unit` → `UnitOccupancy`), değiştirilemez muhasebe defteri (`LedgerEntry`), fişli/fişsiz harcama (`ExpenseRecord`), çift yönlü banka ekstresi (`BankStatementImport`/`Line`/`BankMatchRule`), V2 online ödeme (`PaymentIntent`, `IPaymentGatewayProvider`) ve CMS (`CmsPageContent`, `ContactInquiry`).
- Lokal API portu: `5007` (Gateway üzerinden `/api/site-management/**`).
- Angular 21 + Tailwind CSS v4 istemcisi: `clients/site-management` (port `4204`).
- Sistem Yöneticisi modülü: `clients/admin-panel` (`/dashboard/site-management`).

## Lokal Çalıştırma
```powershell
dotnet build services/site-management-service/SiteManagement.API/SiteManagement.API.csproj
dotnet run --project services/site-management-service/SiteManagement.API/SiteManagement.API.csproj
```

Docker development overlay:
```powershell
docker compose -f docker-compose.yml -f docker-compose.site-management.yml up -d --build site-management-db site-management-service
```

Web istemcisi:
```powershell
cd clients/site-management
npm install
npm start
```
