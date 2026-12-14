D="$1"; B="C:/Users/johne/source/repos/Bishop.Flow/Bishop.Flow-spike/spikes/AsrBench/bin/Release/net10.0/AsrBench.exe"
cd "$D"
run() { echo "=== $1 $2 $(date +%T)"; "$B" "$1" --data data/LibriSpeech/test-other --models models --per-speaker 4 --out results ${2:+--threads $2} 2>&1 | grep -E "summary|rror|xception|backend" ; }
for e in whisper-turbo-cuda whisper-turbo-cuda-beam whisper-medium-cuda-beam whisper-small-cpu whisper-small-cpu-beam whisper-turbo-cpu; do run $e 8; done
until grep -q ALLDONE fetch.log; do sleep 30; done
for e in parakeet-v2 parakeet-ultra parakeet-unified nemotron cohere-nano qwen3 cohere-14; do run $e 8; done
run parakeet-v2@cuda 8
echo BENCHDONE
