#include "room_convolution.hpp"

#include <algorithm>
#include <chrono>
#include <cstdlib>
#include <iostream>
#include <memory>

using namespace watcher::audio;
using Clock = std::chrono::steady_clock;

constexpr double callback_budget_us = 1500.0;

float expected_sample(const Impulse &impulse, std::size_t frame, std::size_t onset, float amplitude) {
    if (frame == onset)
        return amplitude * room_dry;
    if (frame < onset + block_size || frame >= onset + block_size + impulse.size())
        return 0;
    return amplitude * impulse[frame - onset - block_size] * room_wet;
}

bool verify_impulse(const Impulse &impulse) {
    constexpr std::size_t right_onset = block_size + 173;
    constexpr float tolerance = 0.000003f;
    auto convolver = std::make_unique<RoomConvolution>(impulse);
    for (std::size_t frame = 0; frame < impulse.size() + right_onset + block_size; ++frame) {
        const auto output = convolver->process({frame == 0 ? 0.5f : 0.0f, frame == right_onset ? -0.25f : 0.0f});
        const auto left = expected_sample(impulse, frame, 0, 0.5f);
        const auto right = expected_sample(impulse, frame, right_onset, -0.25f);
        if (!std::isfinite(output.left) || !std::isfinite(output.right) ||
            std::abs(output.left - left) > tolerance || std::abs(output.right - right) > tolerance) {
            std::cerr << "Incorrect convolution output at sample " << frame << '\n';
            return false;
        }
    }
    return true;
}

double benchmark(const Impulse &impulse) {
    constexpr std::size_t warmup_blocks = 200;
    constexpr std::size_t measured_blocks = 2400;
    std::array<double, measured_blocks> durations{};
    auto convolver = std::make_unique<RoomConvolution>(impulse);
    float checksum = 0.0f;

    for (std::size_t block = 0; block < warmup_blocks + measured_blocks; ++block) {
        const auto start = Clock::now();
        for (std::size_t sample = 0; sample < block_size; ++sample) {
            const float input = ((sample + 11 * block) % 97) / 194.0f - 0.25f;
            const auto output = convolver->process({input, -input});
            checksum += output.left - output.right;
        }
        const auto elapsed = std::chrono::duration<double, std::micro>(Clock::now() - start).count();
        if (block >= warmup_blocks)
            durations[block - warmup_blocks] = elapsed;
    }
    std::sort(durations.begin(), durations.end());
    const double p99_us = durations[measured_blocks * 99 / 100 - 1];
    std::cout << "Native offline 48000 Hz / 512 frames. blocks=" << measured_blocks
              << " p99_us=" << p99_us << " max_us=" << durations.back() << " checksum=" << checksum << '\n';
    return p99_us;
}

int main() {
    const auto impulse = reference_room_ir();
    if (!verify_impulse(impulse))
        return EXIT_FAILURE;
    if (benchmark(impulse) > callback_budget_us) {
        std::cerr << "Convolution exceeded the 1500 us p99 block budget.\n";
        return EXIT_FAILURE;
    }
    return EXIT_SUCCESS;
}
