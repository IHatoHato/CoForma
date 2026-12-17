#include "whisper.h"
#include <string>
#include <cstring>
#include <memory>

#ifdef _WIN32
#define EXPORT __declspec(dllexport)
#else
#define EXPORT __attribute__((visibility("default")))
#endif

// Caller serializes requests. Release model memory between notes on standalone VR.
extern "C" EXPORT int transcribe(const char* path, const float* pcm, int count,
                                 char* output, int capacity) {
    try {
        auto config = whisper_context_default_params();
        config.use_gpu = false;
        std::unique_ptr<whisper_context, decltype(&whisper_free)> ctx(
            whisper_init_from_file_with_params(path, config), whisper_free);
        if (!ctx) return -1;
        auto p = whisper_full_default_params(WHISPER_SAMPLING_GREEDY);
        p.language = "auto";
        p.n_threads = 3;
        p.translate = false;
        p.initial_prompt = u8"古建筑修复现场记录。测量、勘察、木柱、梁架、斗拱、榫卯。";
        p.no_context = true;
        p.print_progress = p.print_realtime = p.print_timestamps = false;
        p.suppress_nst = true;
        p.temperature_inc = 0;
        if (whisper_full(ctx.get(), p, pcm, count)) return -2;
        std::string text;
        for (int i = 0; i < whisper_full_n_segments(ctx.get()); ++i)
            if (whisper_full_get_segment_no_speech_prob(ctx.get(), i) < 0.65f)
                text += whisper_full_get_segment_text(ctx.get(), i);
        if (text.size() >= static_cast<size_t>(capacity)) return -3;
        std::memcpy(output, text.data(), text.size());
        return static_cast<int>(text.size());
    } catch (...) { return -4; }
}

