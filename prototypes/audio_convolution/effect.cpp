#include "room_convolution.hpp"

#include <godot_cpp/classes/audio_effect.hpp>
#include <godot_cpp/classes/audio_effect_instance.hpp>
#include <godot_cpp/classes/audio_frame.hpp>
#include <godot_cpp/classes/audio_server.hpp>
#include <godot_cpp/core/class_db.hpp>
#include <godot_cpp/godot.hpp>
#include <godot_cpp/variant/dictionary.hpp>

#include <algorithm>
#include <atomic>
#include <chrono>
#include <limits>

namespace watcher::audio {

using namespace godot;

class CallbackTimings {
public:
    using Clock = std::chrono::steady_clock;

    void record(uint32_t frames, Clock::duration duration) {
        const auto elapsed = std::chrono::duration_cast<std::chrono::microseconds>(duration).count();
        const auto microseconds = static_cast<uint32_t>(elapsed);
        const auto bucket = std::min(microseconds / bucket_us, bucket_count - 1);
        histogram_[bucket].fetch_add(1, std::memory_order_relaxed);
        maximum_us_.store(std::max(load(maximum_us_), microseconds), std::memory_order_relaxed);
        min_frames_.store(std::min(load(min_frames_), frames), std::memory_order_relaxed);
        max_frames_.store(std::max(load(max_frames_), frames), std::memory_order_relaxed);
    }

    Dictionary snapshot() const {
        std::array<uint32_t, bucket_count> counts{};
        uint32_t callbacks = 0;
        for (std::size_t i = 0; i < counts.size(); ++i) {
            counts[i] = load(histogram_[i]);
            callbacks += counts[i];
        }
        Dictionary result;
        result["callbacks"] = callbacks;
        result["p99_us"] = percentile99(counts, callbacks);
        result["max_us"] = load(maximum_us_);
        result["min_frames"] = callbacks ? load(min_frames_) : 0;
        result["max_frames"] = load(max_frames_);
        return result;
    }

private:
    static constexpr uint32_t bucket_us = 10;
    static constexpr uint32_t bucket_count = 600;
    static_assert(std::atomic<uint32_t>::is_always_lock_free);
    std::array<std::atomic<uint32_t>, bucket_count> histogram_{};
    std::atomic<uint32_t> maximum_us_{0};
    std::atomic<uint32_t> min_frames_{std::numeric_limits<uint32_t>::max()};
    std::atomic<uint32_t> max_frames_{0};

    static uint32_t load(const std::atomic<uint32_t> &value) {
        return value.load(std::memory_order_relaxed);
    }

    static uint32_t percentile99(const std::array<uint32_t, bucket_count> &counts, uint32_t callbacks) {
        if (callbacks == 0)
            return 0;
        const uint32_t rank = (callbacks * 99 + 99) / 100;
        uint32_t seen = 0;
        for (uint32_t i = 0; i < counts.size(); ++i) {
            seen += counts[i];
            if (seen >= rank)
                return (i + 1) * bucket_us;
        }
        return bucket_count * bucket_us;
    }
};

class WatcherRoomConvolutionInstance : public AudioEffectInstance {
    GDCLASS(WatcherRoomConvolutionInstance, AudioEffectInstance);

public:
    void _process(const void *source, AudioFrame *target, int32_t count) override {
        const auto start = CallbackTimings::Clock::now();
        const auto *input = static_cast<const AudioFrame *>(source);
        for (int32_t i = 0; i < count; ++i) {
            const auto output = room_.process({input[i].left, input[i].right});
            target[i].left = output.left;
            target[i].right = output.right;
        }
        timings_.record(count, CallbackTimings::Clock::now() - start);
    }

    bool _process_silence() const override {
        return true;
    }

    Dictionary timing_snapshot() const {
        return timings_.snapshot();
    }

protected:
    static void _bind_methods() {
        ClassDB::bind_method(D_METHOD("timing_snapshot"), &WatcherRoomConvolutionInstance::timing_snapshot);
    }

private:
    RoomConvolution room_{reference_room_ir()};
    CallbackTimings timings_;
};

class WatcherRoomConvolution : public AudioEffect {
    GDCLASS(WatcherRoomConvolution, AudioEffect);

public:
    Ref<AudioEffectInstance> _instantiate() override {
        ERR_FAIL_COND_V_MSG(
            AudioServer::get_singleton()->get_mix_rate() != sample_rate,
            Ref<AudioEffectInstance>(),
            "The Watcher convolution probe requires a 48 kHz mixer."
        );
        Ref<WatcherRoomConvolutionInstance> instance;
        instance.instantiate();
        return instance;
    }

protected:
    static void _bind_methods() {}
};

void initialize(ModuleInitializationLevel level) {
    if (level != MODULE_INITIALIZATION_LEVEL_SCENE)
        return;
    ClassDB::register_class<WatcherRoomConvolutionInstance>();
    ClassDB::register_class<WatcherRoomConvolution>();
}

void terminate(ModuleInitializationLevel) {}

} // namespace watcher::audio

extern "C" GDExtensionBool GDE_EXPORT watcher_audio_convolution_init(
        GDExtensionInterfaceGetProcAddress address,
        GDExtensionClassLibraryPtr library,
        GDExtensionInitialization *initialization) {
    godot::GDExtensionBinding::InitObject bindings(address, library, initialization);
    bindings.register_initializer(watcher::audio::initialize);
    bindings.register_terminator(watcher::audio::terminate);
    bindings.set_minimum_library_initialization_level(godot::MODULE_INITIALIZATION_LEVEL_SCENE);
    return bindings.init();
}
