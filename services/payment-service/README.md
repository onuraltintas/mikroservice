# payment-service

Ortak ödeme servisi (28.11.2026): sahibin kendi iyzico/PayTR hesabıyla kartla ödeme, sağlayıcı geri çağrıları ve havale
yardımcıları (ekstre okuma, IBAN, ödeme kodu). Ürünler iç servis anahtarıyla çağırır; sonuç `PaymentCheckoutCompletedV1`
olarak yayınlanır. Yerel port 5011. İşletim: `docs/PAYMENT_SERVICE_RUNBOOK.md`.

Migration: `dotnet ef migrations add <Ad> -p Payment.Infrastructure -s Payment.API -o Migrations`
