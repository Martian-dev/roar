#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/.."
model=sherpa-onnx-nemotron-speech-streaming-en-0.6b-160ms-int8-2026-04-25
sha=0ae73a41cd51599dc7cac9ac083d9d35de53d762ca45923505fde47a3751814b
mkdir -p models/en
cd models
if [[ ! -f en.tar.bz2 ]]; then
  curl -fL --retry 3 -C - "https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models/$model.tar.bz2" -o en.partial
  mv en.partial en.tar.bz2
fi
if [[ "$(shasum -a 256 en.tar.bz2 | cut -d' ' -f1)" != "$sha" ]]; then
  echo "Bad archive. Remove models/en.tar.bz2 and retry." >&2
  exit 1
fi
tar -xjf en.tar.bz2 --strip-components=1 -C en
