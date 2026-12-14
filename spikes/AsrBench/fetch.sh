set -e
D="$1"; cd "$D/models"
base=https://github.com/k2-fsa/sherpa-onnx/releases/download/asr-models
for m in sherpa-onnx-nemo-parakeet-tdt-0.6b-v2-int8 sherpa-onnx-nemo-parakeet-tdt-0.6b-ultra-int8 sherpa-onnx-nemo-parakeet-unified-en-0.6b-int8-non-streaming sherpa-onnx-nemotron-3.5-asr-streaming-0.6b-1120ms-int8-2026-06-11 sherpa-onnx-cohere-transcribe-2.0-nano-int8 sherpa-onnx-qwen3-asr-0.6B-int8-2026-03-25 sherpa-onnx-cohere-transcribe-14-lang-int8-2026-04-01; do
  [ -d "$m" ] && continue
  echo "== $m"; curl -sSL -o "$m.tar.bz2" "$base/$m.tar.bz2" && tar -xjf "$m.tar.bz2" && rm "$m.tar.bz2"
done
cd "$D/data"
[ -d LibriSpeech ] || { curl -sSL -o test-other.tar.gz https://www.openslr.org/resources/12/test-other.tar.gz && tar -xzf test-other.tar.gz && rm test-other.tar.gz; }
echo ALLDONE
