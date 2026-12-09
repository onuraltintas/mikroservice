# Dönüşüm servisinin tam imajı: NVIDIA GB10 / ARM64 için NGC'nin PyTorch imajı üzerine
# Docling ve bağımsız metin/OCR araçları kurulur. Çekmek için önce: docker login nvcr.io
ARG TABAN=nvcr.io/nvidia/pytorch:25.10-py3
FROM ${TABAN}

WORKDIR /srv/donusum

# Docling'in tablo modeli OpenCV kullanır; poppler ve tesseract bağımsız metin karşılaştırması içindir.
RUN apt-get update \
    && DEBIAN_FRONTEND=noninteractive apt-get install -y --no-install-recommends \
        libglib2.0-0 libgl1 libsm6 libxext6 libxrender1 libxkbcommon0 libxcb1 \
        poppler-utils tesseract-ocr tesseract-ocr-tur tesseract-ocr-eng \
    && rm -rf /var/lib/apt/lists/*

COPY requirements.txt ./
RUN python -m pip install --no-cache-dir --constraint /etc/pip/constraint.txt -r requirements.txt

COPY app ./app
COPY tests ./tests

ENV PYTHONUNBUFFERED=1 \
    PYTHONPATH=/srv/donusum \
    TOKENIZERS_PARALLELISM=false \
    HF_HOME=/models/huggingface

# Kap içinde bütün arayüzleri dinler; dışarıya yalnız WireGuard adresinden açılır (infrastructure/gpu/docker-compose.gpu.yml).
CMD ["python", "-m", "uvicorn", "app.servis:app", "--host", "0.0.0.0", "--port", "8010"]
