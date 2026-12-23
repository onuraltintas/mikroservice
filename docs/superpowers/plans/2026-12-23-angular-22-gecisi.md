# Angular 21 → 22 Geçişi — Uygulama Planı

> **Ajanlar için:** Bu plan `superpowers:executing-plans` veya `superpowers:subagent-driven-development` ile adım adım uygulanır. Adımlar `- [ ]` ile işaretlenir. Bu belge yalnızca plandır; onay alınmadan kod değişikliği, push veya canlıya alma yapılmaz.

**Amaç:** `clients/` altındaki dört Angular uygulamasını (ve onların derlediği `clients/shared` kaynaklarını) Angular 21.2'den Angular 22.3'e taşımak. Böylece derleme aracının kullandığı `beasties` 0.5.5'e, o da `domutils` 4.x'e geçer ve CI'daki "Fail on vulnerable npm packages" adımını kıran iki domutils açığı (GHSA-42h4-gpjh-8xhf, GHSA-67qx-9g9r-35qr) kalıcı olarak kapanır. Geçiş bitince `tools/ci/npm-audit.mjs`'teki tarihli domutils istisnası silinir.

**Neden şimdi, neden bu sürüm:** Angular 21'in en son sürümü (21.2.34) bile `beasties` 0.4.1'i sabitliyor; açık yalnızca derleme aracında, servis edilen kodda değil. `@angular/build@22.3.2` → `beasties@0.5.5` → `domhandler@6`, `css-select@7`, `htmlparser2@12`, `dom-serializer@3` (domutils 4.x zinciri). Bu, npm kayıt defterinden 23.12.2026'da doğrulandı.

**Hedef sürümler (23.12.2026 itibarıyla en son kararlı):**

| Paket grubu | Şimdi | Hedef |
| -- | -- | -- |
| `@angular/core`, `common`, `compiler`, `compiler-cli`, `forms`, `platform-browser`, `platform-server`, `router`, `animations` | 21.2.25 | **22.3.4** |
| `@angular/build`, `@angular/cli`, `@angular/ssr` (araç paketleri ayrı numaralanır) | 21.2.28 | **22.3.2** |
| `@angular/material`, `@angular/cdk` | 21.2.14 | **22.3.4** |
| `typescript` | ~5.9.2 | **~6.0.3** (Angular 22 `>=6.0 <6.1` istiyor; TS 7 desteklenmiyor) |
| Node.js (derleme) | Dockerfile'larda 22.14.0 | **≥ 22.22.3 veya ≥ 24.15.0** (öneri: `node:22.24.0-alpine`) |

> Not: Görevde "22.3.4" geçiyor; bu çerçeve (framework) paketlerinin sürümü. CLI/build/ssr araç paketlerinin en son kararlı sürümü **22.3.2**'dir (`npm view @angular/build dist-tags`).

---

## 1. Mevcut durum ve bağımlılık envanteri

### 1.1 Projeler

| Proje | Bileşen sayısı (changeDetection belirtilmiş) | Özellikler | Test |
| -- | -- | -- | -- |
| `course-management` | 1 (0) | En küçük; Material yok, SSR yok | Yok (CI'da yalnız derleme + Playwright smoke) |
| `site-management` | 54 (0) | SSR `outputMode: static` (prerender), `@lucide/angular`, Tailwind 4, `clients/shared` (1 içe aktarma) | Birim testi yok |
| `speed-reading` | 119 (14) | Material/CDK, zone.js, `ngx-quill`, `ng2-charts`, `ngx-mat-select-search`, `@angular/animations`, `clients/shared` (16) | **Karma + Jasmine** (163 spec) + `test:contracts` |
| `admin-panel` | 378 (63) | 4 Angular projesi (`admin-panel`, `staff-portal`, `maxkampus`, `maxogren`), SSR `outputMode: server` + Express 5, Material/CDK, Tiptap, Ketcher/React, `angular-oauth2-oidc`, `@abacritt/angularx-social-login`, `clients/shared` (31) | **Vitest** (`@angular/build:unit-test`) ×4 proje + coaching regresyonu + Playwright smoke |
| `shared` | — | `package.json` **yok**; Angular içe aktarımı **yok** (saf TS + SCSS). Tüketen uygulamaların derleyicisiyle derlenir | Tüketen uygulamaların testleri |

### 1.2 Üçüncü taraf paketlerin Angular 22 uyumu (npm peerDependencies, 23.12.2026)

| Paket | Proje | Şimdi | Angular 22 ile | Karar |
| -- | -- | -- | -- | -- |
| `@lucide/angular` | site-management | ^1.82.0 | peer `>=17` → uyumlu | Aynı kalır (isteğe bağlı 1.95.0) |
| `ngx-quill` | speed-reading | ^28.0.1 (peer `^20`!) | 31.x peer `^22.0.0`, Node `^22.22.3` | **31.0.1'e yükselt** (zorunlu) |
| `ng2-charts` | speed-reading | ^8.0.0 | 8.x peer `>=19` → uyumlu; en son 11.0.0 | 8 kalır (major yükseltme ayrı iş) |
| `ngx-mat-select-search` | speed-reading | ^8.0.4 | 8.x peer Material `^22` dahil | Aynı kalır |
| `zone.js` | speed-reading | ~0.16.0 | core peer `~0.15 \|\| ~0.16` | Aynı kalır |
| `angular-oauth2-oidc` | admin-panel | ^20.0.2 | peer `>=20` → uyumlu; 22.0.2 var | Aynı kalır (isteğe bağlı 22.0.2; ayrı commit) |
| `@abacritt/angularx-social-login` | admin-panel | ^2.5.1 | 2.6.0 peer `>=21.2.6` | Aynı kalır |
| `vitest` | admin-panel | 4.1.12 | build peer `^4.0.8 \|\| ^5.0.0` | Aynı kalır (5.x ayrı iş) |
| `jsdom`, `@types/node` | admin-panel, speed-reading | 27 / ^20 | Uyumlu | `@types/node` ^22'ye alınması önerilir (Node 22+ zorunlu olduğu için) |
| `karma`, `jasmine-core` | speed-reading | 6.4 / 5.8 | `@angular/build:karma` 22'de hâlâ var; `istanbul-lib-instrument` artık isteğe bağlı peer | Karma kalır; `ng update` `istanbul-lib-instrument`'ı ekler |
| `tailwindcss`, `@tailwindcss/postcss`, `postcss` | admin, site, speed | 4.x / 8.5 | build peer `tailwindcss ^4`, `postcss ^8.4` | Aynı kalır |
| `@fontsource*`, `chart.js`, `date-fns`, `rxjs`, Tiptap, Ketcher, React, KaTeX, MathLive… | çeşitli | — | Angular'a bağlı değil | Aynı kalır |

### 1.3 `overrides` (dört `package.json`'da aynı)

```json
"overrides": { "piscina": "5.3.2", "undici": "7.30.1", "tar": "8.1.2", "vite": "7.3.8" }
```

- **`vite: 7.3.8` override'ı Angular 22 ile çakışır:** `@angular/build@22.3.2` `vite@8.3.8` istiyor. Override kaldırılmazsa build'e yanlış major vite zorlanır. → **Kaldır** (veya `8.3.8`'e çek; yalnızca yeni bir güvenlik nedeni varsa).
- `piscina 5.3.2`: build 22.3.2 zaten 5.3.2 kullanıyor → override gereksiz, kaldırılabilir.
- `undici`, `tar`: build 22'nin doğrudan bağımlılığı değil; geçici bağımlılıkta kalıyorlarsa ve audit temizse kaldır, değilse tut. Karar `npm ls undici tar` + audit çıktısına göre verilir (bkz. Görev 1 adım 6).

---

## 2. Angular 22'nin kırıcı değişiklikleri ve bu kod tabanına etkisi

Kaynak: `angular/angular`, `angular/angular-cli`, `angular/components` CHANGELOG 22.0.0 bölümleri ve paketlerin `migrations.json` dosyaları (23.12.2026'da indirilip okundu).

### 2.1 `ng update` ile otomatik çalışan migration'lar

| Migration | Ne yapar | Bizdeki etkisi |
| -- | -- | -- |
| `change-detection-eager` (core) | `changeDetection` belirtilmemiş **tüm** bileşenlere `ChangeDetectionStrategy.Eager` ekler | **En büyük fark.** v22'de belirtilmeyen bileşenler varsayılan **OnPush** oluyor. Migration eski davranışı korur: ~474 bileşene (admin 315, speed 105, site 54, course 1) satır ekler. Diff büyük ama mekaniktir |
| `strict-templates-default` | `strictTemplates` yoksa `false` ekler | Dört projede zaten `true` → değişiklik yok |
| `strict-safe-navigation-narrow` | `nullishCoalescingNotNullable` ve `optionalChainNotNullable` tanılarını kapatır | tsconfig'e satır ekler; daha sonra açılıp temizlenebilir |
| `safe-optional-chaining` | Şablonlardaki `?.` ifadelerini `$safeNavigationMigration()` ile sarar (eski null/undefined anlamını korur) | Şablon diff'i olur; gözden geçirilmeli |
| `can-match-snapshot-required` | `canMatch` çağrılarına üçüncü argümanı ekler | admin-panel ve maxogren'de fonksiyonel `canMatch` guard'ları var; büyük olasılıkla değişiklik yok, sınıf uygulaması varsa eklenir |
| `incremental-hydration` | `provideClientHydration()`'a `withNoIncrementalHydration()` ekler | admin-panel `app.config.ts` (`withEventReplay()` ile) etkilenir |
| `http-xhr-backend` | v22'de `provideHttpClient()` varsayılanı fetch oldu; eski XHR davranışını korumak için `withXhr()` ekler | **Uygulamada görüldü:** course-management, site-management, speed-reading uygulamaları ve admin-panel/speed-reading spec'lerine `withXhr()` eklendi. admin-panel uygulamaları zaten `withFetch()` kullanıyor |
| `model-output` | Çakışan çift output'ları düzeltir | Derleme hatası olursa ortaya çıkar |
| `trust-proxy-headers` (CLI) | `AngularNodeAppEngine`'e `trustProxyHeaders` ekler | admin-panel `server.ts` zaten veriyor → yok |
| `update-workspace-config` (CLI) | `angular.json` güncellemesi | Diff gözden geçirilir |
| `add-istanbul-instrumenter` (CLI) | Karma kullanılıyorsa `istanbul-lib-instrument` ekler | speed-reading |
| `migration-v22` (Material/CDK) | Material/CDK API yeniden adlandırmaları | speed-reading, admin-panel |
| `migrate-karma-to-vitest` (CLI) | **İsteğe bağlı** | **Seçilmeyecek.** speed-reading Karma'da kalır; Vitest'e geçiş ayrı iş |

### 2.2 Elle kontrol edilecek kırıcı değişiklikler

| Değişiklik | Kontrol |
| -- | -- |
| TypeScript < 6.0 desteklenmiyor | TS 6.0 yeni sıkılıklar/eskime uyarıları getirir; `tsc` hataları proje proje düzeltilir. Tüm `tsconfig*.json` dosyaları (admin-panel'de 7 tane) derlenmeli |
| Router: `paramsInheritanceStrategy` varsayılanı `'emptyOnly'` → `'always'` | Üst rota parametreleri artık alt rotalara iner. Davranışı korumak için her uygulamanın `provideRouter(...)` çağrısına `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })` eklenir (bilinçli karar; ileride kaldırılabilir) |
| Router: `TitleStrategy.getResolvedTitleForRoute` dönüş tipi `string \| undefined` | Özel `TitleStrategy` varsa tip hatası çıkar |
| Router: `provideRoutes()` kaldırıldı | `grep provideRoutes` → kullanılmıyor |
| Forms: `min`/`max` doğrulayıcıları string kabul etmiyor | Şablonlarda `[min]="'0'"` / `min="{{…}}"` gibi string bağlamalar sayıya çevrilir |
| Compiler: `data-` önekli attribute artık input/output bağlamıyor | `data-` adlı input'lar varsa yeniden adlandırılır |
| Compiler: aynı input/output'a çift bağlama ve birden fazla eşleşen seçici derleme hatası | Derleme hatası olarak görünür |
| Compiler: şablonda `in` değişkeni hata | Derleme hatası olarak görünür |
| Core: `ComponentFactoryResolver`, `createNgModuleRef`, `ChangeDetectorRef.checkNoChanges` kaldırıldı | `grep` → kullanılmıyor (doğrulandı) |
| Core: leave animasyonları artık yalnız kaldırılan elemanla sınırlı değil | speed-reading (`@angular/animations`) ve `animate.leave` kullanan yerlerde görsel kontrol |
| platform-browser: kullanılmadığı düşünülen `host` stilleri kaldırılıyor; HammerJS kaldırıldı | `ViewEncapsulation.None` kullanan bileşenlerde görsel kontrol; Hammer kullanılmıyor |
| SSR: Host doğrulaması başarısızsa CSR'ye düşmek yerine **400** dönüyor | admin-panel `allowedHosts` listesinde tüm canlı alan adları (eduivme, maxkoç, maxkampüs, maxöğren, personel) olmalı; `resolveServerAllowedHosts` ve `ADMIN_PANEL_ADDITIONAL_ALLOWED_HOSTS` kontrol edilir. site-management `static` olduğu için etkilenmez |
| `ng serve`: `PORT` ortam değişkeni `--port`'tan önce gelir | Yerel geliştirme notu; site (4204) ve course (4203) portları `PORT` tanımlıysa ezilir |
| CDK: `FocusTrap` injector zorunlu, `DropListRef.drop` event zorunlu, `ContextMenuTracker`→`MenuTracker`, bazı sabitler kaldırıldı | Material migration'ı çoğunu yapar; kalanlar derleme hatası olarak görünür |
| Material: `MatListOption.checkboxPosition` → `togglePosition`; rest-argümanlı yapıcılar kaldırıldı | Material sınıfını `extends` eden bileşen varsa `super(...)` çağrısı güncellenir |
| Material: sidenav açıkken içerik `inert`, menü/select davranış düzeltmeleri | Görsel/etkileşim smoke testi |
| Node 20 desteği bitti; Node `^22.22.3 \|\| ^24.15.0` | Dockerfile'lar (22.14.0) güncellenmeli |
| Vite 7 → 8 (build içinde) | Chunk adları/boyutları değişebilir; bütçeler (`budgets`) ve Ketcher/React/Tiptap gibi ağır paketlerin paketlenmesi kontrol edilir |

---

## 3. Sıra ve `shared` bağımlılığı

`clients/shared` ayrı bir paket değildir; içinde Angular içe aktarımı yoktur ve her uygulama onu kendi TS derleyicisiyle derler. Bu yüzden ayrı bir "shared yükseltmesi" yoktur, ama TS 6'ya uyumu ilk tüketen projede doğrulanır ve sonraki projeler aynı dosyaları derler.

**Sıra (küçükten büyüğe, riski kademeli artırarak):**

1. `course-management` — en küçük; zincirin (TS 6, vite 8, overrides, Node) çalıştığını kanıtlar.
2. `site-management` — SSR prerender, Lucide, Tailwind; `shared`'ı ilk kez TS 6 ile derler.
3. `speed-reading` — Material, Karma, ngx-quill 31, zone.js; `shared`'ın büyük kısmını derler.
4. `admin-panel` — en büyük; 4 proje, SSR sunucusu, Vitest.
5. CI ve denetim istisnasının kaldırılması.

Her proje **bağımsızdır** (ayrı `package-lock.json`); bir proje takılırsa diğerleri ilerleyebilir. Yine de tek dal, proje başına bir commit önerilir: geri alma proje bazında `git revert` ile yapılır.

**Çalışma ortamı:** Ana çalışma ağacında `content-packs/` satır sonu değişiklikleri ve `.uitest-*` dosyaları var; `ng update` kirli ağaçta durur. Geçiş `main`'den açılan ayrı bir git worktree'de (`chore/angular-22` dalı) yapılır. `--allow-dirty` kullanılmaz.

---

## 4. Görevler

### Görev 0: Hazırlık

- [ ] `main`'den `chore/angular-22` dalıyla yeni worktree aç (`superpowers:using-git-worktrees`).
- [ ] Windows makinede Node sürümünü kontrol et: `node -v` ≥ 22.22.3 veya ≥ 24.15.0 olmalı (23.12.2026'da 24.22.1 ✓).
- [ ] Linux makinede (`/home/onur/Projects/...`) Node sürümünü kontrol et: `node -v` ≥ 22.22.3 veya ≥ 24.15.0 olmalı. Altındaysa geçişe başlamadan önce güncelle (öneri: Node 24 LTS); `npm -v` de not edilir. Bu kontrol yapılmadan Linux'ta `npm ci` / `ng build` çalıştırılmaz.
- [ ] Taban çizgisi: her projede mevcut `npm ci` + build (+ test) sürelerini ve `dist` boyutlarını not et (bütçe karşılaştırması için).
- [ ] Domutils istisnasının `tools/ci/npm-audit.mjs`'e girdiğini doğrula (diğer oturumun işi). Girmediyse geçiş PR'ı CI'da audit adımında kırmızı kalır; bu beklenen durumdur.

**Doğrulama:** Temiz worktree, `git status` boş.

### Görev 1: course-management

- [ ] `cd clients/course-management`
- [ ] `npx @angular/cli@22.3.2 update @angular/core@22.3.4 @angular/cli@22.3.2` (migration'lar soruldukça isteğe bağlı Karma→Vitest **hayır**).
- [ ] `typescript`'i `~6.0.3`'e al (ng update almazsa).
- [ ] `package.json` → `overrides`: `vite` ve `piscina` satırlarını kaldır.
- [ ] `npm install` ile lock'u yenile.
- [ ] `npm ls vite beasties domutils undici tar piscina` → `beasties@0.5.5`, domutils 4.x, `vite@8.x`; `undici`/`tar` override'larının hâlâ gerekip gerekmediğine karar ver.
- [ ] Router yoksa `paramsInheritanceStrategy` adımı atlanır.
- [ ] Migration diff'ini gözden geçir (`changeDetection: ChangeDetectionStrategy.Eager` eklenmesi beklenir).

**Doğrulama:**
```powershell
npm ci
node ../../tools/ci/npm-audit.mjs
npm run build -- --configuration production
```
- Audit domutils istisnası **olmadan** temiz olmalı (geçici olarak istisnayı yerelde yok sayarak `npm audit --audit-level=high` ile de bakılır).
- Playwright smoke: CI'daki "Verify Course Management student and staff panels" adımı yerelde çalıştırılır.

**Risk:** Düşük. Başarısız olursa sorun zincirdedir (TS 6 / vite 8 / Node) ve sonraki projeleri de etkiler; burada çözülür.

### Görev 2: site-management

- [ ] `npx @angular/cli@22.3.2 update @angular/core@22.3.4 @angular/cli@22.3.2`
- [ ] `@angular/ssr`, `@angular/platform-server` 22.3.x'te mi kontrol et.
- [ ] `typescript ~6.0.3`, `overrides` temizliği, `npm install`.
- [ ] `src/app/app.config.ts` → `provideRouter(..., withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' }))`.
- [ ] 54 bileşene `Eager` eklendiğini doğrula.
- [ ] `clients/shared` içe aktarımının TS 6 ile derlendiğini doğrula.

**Doğrulama:**
```powershell
npm ci
node ../../tools/ci/npm-audit.mjs
npm run build
```
- `prebuild` (token üretimi) çalışmalı; prerender edilen sayfa sayısı taban çizgisiyle aynı olmalı.
- `npm start` (4204) → tarayıcıda giriş, aidat/borç, gelir-gider raporu, genel kurul ekranları ve Lucide ikonları elle kontrol.
- CI'da bu projenin ayrı bir frontend işi yok; yalnız .NET build matrisi ve Docker imajı. Dockerfile'ın yerel `docker build` ile derlendiği kontrol edilir (Görev 5).

**Risk:** Orta-düşük. Prerender + `paramsInheritanceStrategy`.

### Görev 3: speed-reading

- [ ] `npx @angular/cli@22.3.2 update @angular/core@22.3.4 @angular/cli@22.3.2 @angular/material@22.3.4` (Karma→Vitest **hayır**).
- [ ] `ngx-quill` → `^31.0.1` (`quill 2.0.2` aynı).
- [ ] `istanbul-lib-instrument` devDependency olarak eklendi mi kontrol et (Karma coverage için).
- [ ] `typescript ~6.0.3`, `@types/node ^22`, `overrides` temizliği, `npm install`.
- [ ] `app.config.ts` → `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })`.
- [ ] Material migration diff'ini ve `styles.scss` tema derlemesini kontrol et.
- [ ] `--ignore-scripts` ile kurulumun hâlâ yeterli olduğunu doğrula (CI bu bayrakla kuruyor).

**Doğrulama:**
```powershell
npm ci --ignore-scripts
node ../../tools/ci/npm-audit.mjs
npm test -- --watch=false --progress=false --browsers=ChromeHeadless
npm run test:contracts
npm run build -- --configuration production
```
- 163 spec'in tamamı geçmeli. OnPush'a bağlı başarısızlık beklenmez (migration Eager ekler); başarısız olan spec'ler `fixture.detectChanges()` / zamanlama açısından incelenir.
- Elle: egzersiz akışları (animasyonlar), Quill editörü, grafikler (`ng2-charts`), mat-select-search, raporlar.

**Risk:** Orta. Leave animasyonu davranışı, Material görsel farkları, ngx-quill major atlaması (28→31).

### Görev 4: admin-panel

- [ ] `npx @angular/cli@22.3.2 update @angular/core@22.3.4 @angular/cli@22.3.2 @angular/material@22.3.4` (dört proje birlikte migrate olur).
- [ ] `typescript ~6.0.3`, `@types/node ^22`, `overrides` temizliği, `npm install --legacy-peer-deps` (CI ile aynı). `--legacy-peer-deps`'in hâlâ gerekip gerekmediğini `npm install` (bayraksız) deneyerek not et; kaldırmak ayrı karar.
- [ ] Dört `app.config.ts` (admin-panel, staff-portal, maxkampus, maxogren) → `withRouterConfig({ paramsInheritanceStrategy: 'emptyOnly' })`.
- [ ] `provideClientHydration(withEventReplay(), withNoIncrementalHydration())` eklendiğini doğrula.
- [ ] `server.ts`: `allowedHosts` tüm canlı alan adlarını kapsıyor mu; bilinmeyen Host artık 400 döndürür. `server-config.spec.ts`'ye bu davranış için test eklenmesi değerlendirilir.
- [ ] 7 tsconfig dosyasının hepsi TS 6 ile derleniyor mu (`tsconfig.yks.spec.json`, `tsconfig.target-admissions.spec.json` vb.).
- [ ] Ketcher/React/Tiptap/MathLive içeren lazy chunk'ların vite 8 ile derlendiğini ve bütçeleri aşmadığını kontrol et.

**Doğrulama (CI'daki sırayla):**
```powershell
npm ci --legacy-peer-deps
node ../../tools/ci/npm-audit.mjs
npm test -- --watch=false --progress=false
npm test -- --project staff-portal --watch=false --progress=false
npm test -- --project maxkampus --watch=false --progress=false
npm test -- --project maxogren --watch=false --progress=false
npm run test:coaching-development
npm run build
npm run build -- --project staff-portal --configuration production --base-href /staff/
npm run build -- --project maxkampus --configuration production
npm run build -- --project maxogren --configuration production
```
- SSR: `npm run serve:ssr:admin-panel` → eduivme ve maxkoç Host başlıklarıyla ana sayfa, `robots.txt`, `sitemap.xml`, favicon; tanımsız Host → 400.
- Playwright smoke'lar: öğrenci koçluk portalı, içerik stüdyosu çizim editörü, maxöğren (CI adımlarıyla aynı).
- Elle: Google/OIDC girişi, SignalR mesajlaşma, Tiptap editörü, Ketcher, H5P, GA4 onayı.

**Risk:** Yüksek (boyut). En çok diff ve en çok üçüncü taraf entegrasyonu burada. Sorun çıkarsa bu commit diğerlerinden bağımsız ertelenebilir; ancak domutils istisnası admin-panel geçmeden kaldırılamaz.

### Görev 5: Docker imajları ve CI

- [ ] Dockerfile'lar (`clients/admin-panel/Dockerfile`, `Dockerfile.maxkampus`, `Dockerfile.maxogren`, `Dockerfile.staff-portal`, `clients/site-management/Dockerfile`, `clients/speed-reading/Dockerfile`): `node:22.14.0-alpine` → `node:22.24.0-alpine` (build ve runtime aşamaları). `docker-compose.*.production.yml`'e dokunulmaz.
- [ ] Her Dockerfile için yerel `docker build` (production compose kullanılmadan).
- [ ] `.github/workflows/ci.yml`:
  - `Speed Reading frontend checks` işi `node-version: 22.x` → `24.x` (diğer işlerle tutarlılık; 22.x de ≥22.22.3'e çözüldüğü için zorunlu değil).
  - Kurulum/test/build komutları aynı kalır (Karma korunduğu için `--browsers=ChromeHeadless` aynı).
  - `--legacy-peer-deps` Görev 4'teki sonuca göre korunur.
- [ ] `e2e.yml`, `production-images.yml` Node/imaj sabitlemeleri kontrol edilir (şu an e2e 24.x).

**Doğrulama:** PR'da tüm "Frontend checks", "Coaching development regression", "Speed Reading frontend checks" işleri yeşil.

### Görev 6: Domutils istisnasının kaldırılması

- [ ] Dört projede `npm ls domutils` yalnız 4.x göstermeli; `npm ls beasties` → 0.5.5.
- [ ] `tools/ci/npm-audit.mjs` → `ACCEPTED` haritasından GHSA-42h4-gpjh-8xhf ve GHSA-67qx-9g9r-35qr satırlarını (ve açıklama yorumunu) sil. picomatch (GHSA-fc5q-39xc-vjpf) istisnası bu işin kapsamı dışında; ayrıca `npm ls picomatch` ile 4.0.7'den yeni bir sürüm gelmiş mi bakılır, gelmediyse kalır.
- [ ] Ayrı commit: `CI: Angular 22 ile kapanan domutils istisnalarını kaldır`.

**Doğrulama:** Dört projede `node ../../tools/ci/npm-audit.mjs` → "Accepted for now" satırında domutils görünmemeli, çıkış kodu 0.

### Görev 7: Kapanış

- [ ] Tüm commit'ler `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` ile biter; yalnız ilgili dosyalar yola göre eklenir.
- [ ] Push ve PR **kullanıcı onayıyla**. Canlıya alma ayrı karar: imajlar yeniden derlenir, yalnız ön yüz değiştiği için migration gerekmez.
- [ ] Canlı sonrası duman testi: tüm alan adlarında ana sayfa, giriş, bir kritik akış; SSR'de 400 alan Host var mı loglardan bakılır.

---

## 5. Riskler ve azaltma

| Risk | Olasılık | Etki | Azaltma |
| -- | -- | -- | -- |
| OnPush varsayılanı yüzünden ekranın güncellenmemesi | Düşük (migration Eager ekler) | Yüksek | Migration sonrası `grep` ile her `@Component`'te `changeDetection` var mı kontrol; elle yazılan yeni bileşenlerde bilinçli seçim |
| `$safeNavigationMigration()` sarmalaması ve null/undefined anlam farkı | Orta | Orta | Şablon diff'i gözden geçirilir; testler + elle smoke |
| `paramsInheritanceStrategy` varsayılan değişikliği | Orta | Orta | Her uygulamada açıkça `'emptyOnly'` |
| TS 6 sıkılıkları çok sayıda derleme hatası | Orta | Orta | Önce course/site ile ölç; gerekiyorsa tsconfig'te geçici ayar, ayrı temizlik işi |
| Vite 8 paketleme farkı (Ketcher/React, bütçeler) | Orta | Orta | Bütçe ve `dist` boyutu karşılaştırması; lazy route'ları elle açmak |
| SSR bilinmeyen Host → 400 (önceden CSR) | Düşük | Yüksek (site erişilemez) | `allowedHosts` listesi canlı alan adlarıyla doğrulanır; canlı sonrası log kontrolü |
| Material görsel/etkileşim farkları | Orta | Düşük-Orta | speed-reading ve admin-panel elle görsel kontrol |
| Docker imajında eski Node → build hatası | Kesin (güncellenmezse) | Yüksek | Görev 5 |
| `--legacy-peer-deps` gizli peer çakışmalarını saklar | Düşük | Düşük | Bayraksız `npm install` denemesi not edilir |
| Diğer oturumun domutils istisnası birleşmeden bu PR açılırsa CI kırmızı | Orta | Düşük | Sıra: önce istisna PR'ı, sonra geçiş |

**Geri alma:** Her proje ayrı commit; sorunlu proje `git revert` ile 21'e döner. Domutils istisnası yalnız tüm projeler 22'de iken silindiği için geri alma sırasında istisna commit'i de geri alınır.

## 6. Uygulama notları (23.12.2026)

- **Sonuçlar:** 1265 speed-reading testi, 2580 admin-panel Vitest testi (dört proje), 186 koçluk regresyon testi, 65 speed-reading sözleşme testi ve dört Playwright smoke testi (15 senaryo) geçti. Dört projenin hepsi derlendi. admin-panel SSR'de bilinen Host'lar 200, bilinmeyen Host 400 dönüyor.
- **Denetim:** Dört projede `npm-audit.mjs` "0 accepted" ile geçiyor. domutils 4.1.2, beasties 0.5.5, vite 8.3.8; `undici`/`tar` ağaçta yok. Bu yüzden `overrides` tamamen kaldırıldı.
- **Test düzeltmesi:** `student-study-plans.component.spec.ts`, gerçek `HttpClient` ile istek atan `CoachingResourcesService`'e bağlıydı. v22'nin varsayılan fetch backend'i jsdom'da hemen hata verdiği için test kırıldı; servis artık taklit ediliyor.
- **Şablon:** speed-reading `exercise-player` şablonunda, zaten null/undefined korumalı iki ifadedeki `$safeNavigationMigration` geri alındı (davranış aynı, sözleşme testleri bu metni arıyor).
- **Yerel ortam tuzakları:** Git Bash, `--base-href /staff/` değerini Windows yoluna çeviriyor; staff-portal'ı PowerShell'den veya `MSYS_NO_PATHCONV=1` ile derle. speed-reading'deki design-tokens sözleşme testi Windows'ta `python3` olmadığı için kırılıyor (Angular'la ilgisiz, Linux CI'da çalışır).
- **Domutils istisnası:** Uygulama anında istisna `origin/main`'de yoktu, bu dalda silinecek bir şey olmadı. İstisna PR'ı önce birleşirse bu dal güncellenirken o satırlar silinmeli (Görev 6).
- **picomatch:** Dört projede picomatch 4.0.7 hâlâ var, ama `npm audit` artık GHSA-fc5q-39xc-vjpf'yi raporlamıyor. picomatch istisnasının kaldırılması ayrıca değerlendirilmeli.

## 7. Kapsam dışı (ayrı işler)

- speed-reading'in Karma → Vitest geçişi (`migrate-karma-to-vitest`, isteğe bağlı migration).
- Bileşenleri bilinçli olarak OnPush'a taşıma ve `Eager` satırlarını azaltma.
- `strict-safe-navigation-narrow` ile kapatılan tanıları yeniden açıp temizleme.
- `ng2-charts` 11, `angular-oauth2-oidc` 22, `vitest` 5 major yükseltmeleri.
- Flutter mobil uygulamalar (Angular değil).
