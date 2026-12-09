# GPU sunucusu kurulumu: WireGuard tüneli, vLLM ve işçiler (ADR-005 A3)

Bu belge bir **talimattır**; adımları sunucularda siz (ya da sunucudaki Claude) çalıştırırsınız. Bu repo üzerinde çalışan
Claude sunuculara bağlanmaz ve kurulum yapmaz.

- **GPU sunucusu:** ASUS Ascent GX10 (ARM64, NVIDIA GB10, 128 GB ortak bellek, Linux). Sizde, üretim sunucusundan ayrı yerde.
- **Üretim sunucusu:** EduPlatform'un çalıştığı sunucu (Litvanya). ai-service burada çalışır.
- **Amaç:** ai-service, GPU sunucusundaki modele ve işçilere yalnız şifreli bir tünelden ulaşsın; GPU sunucusunun
  internete açık hiçbir kapısı olmasın.

## 1. WireGuard nedir, neden gerekli

WireGuard, iki bilgisayar arasında şifreli ve özel bir "sanal kablo" kurar. Kurulunca iki sunucu birbirini özel
adreslerle görür (bu belgede üretim `10.8.0.1`, GPU `10.8.0.2`). Model kapısı (8000) yalnız bu özel adreste dinler;
internetten kimse ulaşamaz. GPU sunucusu ev ya da ofis internetinin arkasında olsa bile çalışır, çünkü bağlantıyı GPU
sunucusu başlatır ve açık tutar: modeminizde port açmanız gerekmez.

## 2. Tüneli kurma

İki sunucuda da:

```bash
sudo apt-get update && sudo apt-get install -y wireguard
umask 077
wg genkey | sudo tee /etc/wireguard/private.key | wg pubkey | sudo tee /etc/wireguard/public.key
```

`private.key` hiçbir yere kopyalanmaz. İki sunucunun `public.key` içeriğini karşılıklı kullanacaksınız.

**Üretim sunucusu** `/etc/wireguard/wg0.conf`:

```ini
[Interface]
Address = 10.8.0.1/24
ListenPort = 51820
PrivateKey = <üretim sunucusunun private.key içeriği>

[Peer]
# GPU sunucusu
PublicKey = <GPU sunucusunun public.key içeriği>
AllowedIPs = 10.8.0.2/32
```

Üretim sunucusunun güvenlik duvarında yalnız **UDP 51820** açılır (`sudo ufw allow 51820/udp` ya da sağlayıcının paneli).

**GPU sunucusu** `/etc/wireguard/wg0.conf`:

```ini
[Interface]
Address = 10.8.0.2/24
PrivateKey = <GPU sunucusunun private.key içeriği>

[Peer]
# Üretim sunucusu
PublicKey = <üretim sunucusunun public.key içeriği>
Endpoint = <üretim sunucusunun genel IP adresi>:51820
AllowedIPs = 10.8.0.1/32
PersistentKeepalive = 25
```

`PersistentKeepalive = 25`, modemin arkasındaki GPU sunucusunun bağlantıyı açık tutmasını sağlar.

İki sunucuda da başlatın ve açılışta çalışacak biçimde kaydedin:

```bash
sudo systemctl enable --now wg-quick@wg0
sudo wg show          # "latest handshake" birkaç saniye önce olmalı
ping -c 3 10.8.0.2    # üretim sunucusundan
```

**Docker notu (üretim):** ai-service bir kap içinde çalışır. Kabın `10.8.0.2` adresine çıkabilmesi için ek ayar
gerekmez (Docker, kap trafiğini sunucunun yönlendirme tablosuyla gönderir). Ulaşamazsa
`sudo sysctl net.ipv4.ip_forward` değerinin 1 olduğuna bakın.

## 3. GPU sunucusunda yığını çalıştırma

Önkoşullar: Docker, NVIDIA Container Toolkit (GX10'un işletim sisteminde hazır gelir; `docker run --rm --gpus all ubuntu nvidia-smi`
ile deneyin) ve NGC hesabı (`docker login nvcr.io`).

GB10 için NVIDIA'nın NGC'deki vLLM imajı kullanılır; genel `vllm/vllm-openai` imajı bu donanımda çalışmaz. Güncel etiketi
NGC kataloğundan alın: https://catalog.ngc.nvidia.com/orgs/nvidia/containers/vllm (NVIDIA'nın kılavuzu:
https://build.nvidia.com/spark/vllm).

```bash
git clone https://github.com/onuraltintas/mikroservice.git && cd mikroservice/infrastructure/gpu
cp .env.example .env && nano .env      # etiket, model, anahtar (openssl rand -hex 32), WireGuard adresi
docker compose -f docker-compose.gpu.yml up -d --build
docker compose -f docker-compose.gpu.yml logs -f vllm     # model inene ve "Application startup complete" görünene kadar
```

Denetim (üretim sunucusundan, tünel üzerinden):

```bash
curl -s -H "Authorization: Bearer <VLLM_API_KEY>" http://10.8.0.2:8000/v1/models
curl -s http://10.8.0.2:8011/saglik && curl -s http://10.8.0.2:8010/saglik && curl -s http://10.8.0.2:8012/saglik
```

GPU sunucusunun yerel ağdaki ya da internetteki adresinden aynı kapılara ulaşılamamalıdır (kapılar yalnız `10.8.0.2`'ye bağlıdır).

**Bellek:** GB10'da bellek CPU ile GPU arasında ortaktır. `VLLM_GPU_MEMORY=0.60` modele belleğin %60'ını ayırır; kalan
arama (gömme modeli), dönüştürme (Docling) ve işletim sistemi içindir. Büyük model seçerseniz bu payı ve
`VLLM_MAX_MODEL_LEN` değerini birlikte ayarlayın.

## 4. ai-service'e tanıtma

Yönetim paneli › Yapay Zekâ › Sağlayıcılar ve modeller:

1. **Sağlayıcı ekle:** tür "Yerel model sunucusu (vLLM, Ollama)", adres `http://10.8.0.2:8000/v1`, API anahtarı
   `.env` dosyasındaki `VLLM_API_KEY`.
2. **Model ekle:** model kimliği `.env` dosyasındaki `VLLM_SERVED_NAME` (varsayılan `yerel`); fiyatlar 0; "Görebileceği
   veri" alanında modelin göreceği sınıfları seçin (öğrenci metni yalnız yerel modele gider).
3. **Dene** düğmesi yanıt vermeli.
4. Kullanım alanlarında modeli sıraya ekleyin; "Nerede çalışsın" seçimi Yerel / API / Otomatik.

İşçiler için ai-service ortam değişkenleri (üretim `.env`; ai-service yayına alınırken):

```
AI_WORKER_SEARCH_URL=http://10.8.0.2:8011
AI_WORKER_CONVERT_URL=http://10.8.0.2:8010
AI_WORKER_SPEECH_URL=http://10.8.0.2:8012
```

Panelde "Sağlayıcılar ve modeller" sayfasının altındaki "Yardımcı servisler" bölümü üçünün de hazır olduğunu göstermeli.

## 5. Sorun giderme

| Belirti | Bakılacak yer |
|---|---|
| `wg show` içinde handshake yok | Üretimde UDP 51820 açık mı; iki taraftaki açık anahtarlar doğru mu; GPU'da `Endpoint` doğru mu |
| Ping var, 8000 yanıt vermiyor | `docker compose ps`; `.env` içindeki `GPU_WG_ADDRESS` `10.8.0.2` mi; vLLM logunda model yüklendi mi |
| Panelde "Dene" 401 veriyor | Sağlayıcıdaki anahtar `VLLM_API_KEY` ile aynı mı |
| Yanıtlar çok yavaş, bellek dolu | `VLLM_GPU_MEMORY` payını ya da modeli küçültün; `free -h` |
| GPU sunucusu kapandı | "Otomatik" işler bütçe varsa buluta gider; "Yalnız kendi sunucumuz" işleri bekler ya da hata verir |
| Tünel yeniden başlatma sonrası gelmiyor | `systemctl status wg-quick@wg0`; `enable` edildi mi |

## 6. Güvenlik özeti

- GPU sunucusunda internete açık kapı yoktur; tüneli kendisi başlatır.
- Model kapısı ayrıca API anahtarı ister; anahtar ai-service'te şifreli saklanır.
- İşçilerde kimlik doğrulama yoktur; bu yüzden yalnız tünel adresinde dinlerler ve yalnız ai-service kullanır.
- Özel anahtarlar (`/etc/wireguard/private.key`) ve `.env` dosyaları repoya, sohbete ya da e-postaya konmaz.
