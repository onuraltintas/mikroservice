# Arama servisinin tam imajı: NVIDIA GB10 / ARM64 için NGC'nin PyTorch imajı üzerine kurulur.
# Çekmek için önce: docker login nvcr.io
ARG TABAN=nvcr.io/nvidia/pytorch:25.10-py3
FROM ${TABAN}

WORKDIR /srv/arama
COPY requirements.txt ./
RUN python -m pip install --no-cache-dir --constraint /etc/pip/constraint.txt -r requirements.txt

COPY app ./app
COPY tests ./tests

ENV PYTHONUNBUFFERED=1 \
    PYTHONPATH=/srv/arama \
    TOKENIZERS_PARALLELISM=false \
    HF_HOME=/models/huggingface

# Kap içinde bütün arayüzleri dinler; dışarıya yalnız WireGuard adresinden açılır (infrastructure/gpu/docker-compose.gpu.yml).
CMD ["python", "-m", "uvicorn", "app.servis:app", "--host", "0.0.0.0", "--port", "8011"]
