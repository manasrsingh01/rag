FROM python:3.13-slim@sha256:168d3a5d10f2152f8e8d77b6843ac82c22a846cfefeef7afdf9aa630404e82a7 AS base
ENV PYTHONDONTWRITEBYTECODE=1 PYTHONUNBUFFERED=1 HF_HUB_DISABLE_TELEMETRY=1 DO_NOT_TRACK=1

FROM base AS build
RUN pip install --no-cache-dir --root-user-action=ignore uv==0.13.13
WORKDIR /app
COPY pyproject.toml uv.lock ./
RUN uv sync --frozen --no-dev --no-cache --link-mode=copy
# The only step that downloads models. At run time the container has no network.
RUN .venv/bin/docling-tools models download --output-dir /models layout tableformer
RUN .venv/bin/docling-tools models download --output-dir /models --rapidocr-backend-lang onnxruntime:ch rapidocr \
 && cd /models/RapidOcr && printf '%s  %s\n' \
  090f04abcd9d9a7498bc4ebf677e4cb9bdce1fe4197ddb7e529f1ef44e1ff94f PP-OCRv6_det_small.onnx \
  e47acedf663230f8863ff1ab0e64dd2d82b838fceb5957146dab185a89d6215c ch_ppocr_mobile_v2.0_cls_mobile.onnx \
  6f327246b50388f3c176ae304bd95767ea6dc0c9ae92153ef8cbe210b3c14884 PP-OCRv6_rec_small.onnx | sha256sum -c -

FROM base
RUN useradd --uid 10001 --no-create-home --shell /usr/sbin/nologin parser
COPY --from=build /app/.venv /app/.venv
COPY --from=build /models /models
COPY src /app/src
ENV PATH=/app/.venv/bin:$PATH PYTHONPATH=/app/src HF_HUB_OFFLINE=1 TRANSFORMERS_OFFLINE=1 HOME=/tmp OMP_NUM_THREADS=4 OPENBLAS_NUM_THREADS=1 MALLOC_ARENA_MAX=2
USER 10001
WORKDIR /app
CMD ["python", "-m", "ragparser.main"]
