#pragma once

#include <array>
#include <cmath>
#include <complex>
#include <cstddef>
#include <cstdint>
#include <utility>

namespace watcher::audio {

constexpr int sample_rate = 48000;
constexpr std::size_t block_size = 512;
constexpr std::size_t fft_size = 2 * block_size;
constexpr std::size_t spectrum_bins = block_size + 1;
constexpr std::size_t partition_count = 40;
constexpr float room_dry = 0.85f;
constexpr float room_wet = 0.42f;

using Impulse = std::array<float, block_size * partition_count>;
using Complex = std::complex<float>;
using FftFrame = std::array<Complex, fft_size>;
using Spectrum = std::array<Complex, spectrum_bins>;
using SpectralHistory = std::array<Spectrum, partition_count>;

struct StereoFrame {
    float left;
    float right;
};

inline Impulse reference_room_ir() {
    constexpr std::size_t first_reflection = 288;
    constexpr std::size_t diffuse_start = 1440;
    Impulse impulse{};
    impulse[first_reflection] = 0.36f;
    impulse[451] = -0.19f;
    impulse[643] = 0.22f;
    impulse[907] = -0.14f;
    impulse[1175] = 0.10f;
    uint32_t noise_state = 0x51d2b035;
    float filtered = 0.0f;
    for (std::size_t frame = diffuse_start; frame < impulse.size(); ++frame) {
        noise_state = 1664525u * noise_state + 1013904223u;
        const float noise = float(noise_state >> 8) / 8388608.0f - 1.0f;
        filtered = 0.78f * filtered + 0.22f * noise;
        const float time = float(frame - diffuse_start) / float(sample_rate);
        impulse[frame] = 0.026f * filtered * std::exp(-16.5f * time);
    }
    return impulse;
}

class Fft {
public:
    Fft() {
        constexpr float tau = 6.2831853071795864769f;
        for (std::size_t i = 0; i < roots_.size(); ++i) {
            const float angle = -tau * float(i) / float(fft_size);
            roots_[i] = {std::cos(angle), std::sin(angle)};
        }
        for (std::size_t i = 1; i < fft_size; ++i)
            reverse_[i] = (reverse_[i / 2] / 2) + ((i % 2) * (fft_size / 2));
    }

    void transform(FftFrame &frame, bool inverse) const {
        for (std::size_t i = 0; i < fft_size; ++i)
            if (i < reverse_[i])
                std::swap(frame[i], frame[reverse_[i]]);
        for (std::size_t width = 2; width <= fft_size; width *= 2)
            stage(frame, width, inverse);
        if (inverse)
            for (auto &bin : frame)
                bin *= 1.0f / float(fft_size);
    }

private:
    std::array<Complex, fft_size / 2> roots_{};
    std::array<std::size_t, fft_size> reverse_{};

    void stage(FftFrame &frame, std::size_t width, bool inverse) const {
        const auto half = width / 2;
        const auto stride = fft_size / width;
        for (std::size_t offset = 0; offset < fft_size; offset += width)
            for (std::size_t j = 0; j < half; ++j) {
                const auto root = roots_[j * stride];
                const auto even = frame[offset + j];
                const auto odd = frame[offset + j + half] * (inverse ? std::conj(root) : root);
                frame[offset + j] = even + odd;
                frame[offset + j + half] = even - odd;
            }
    }
};

class RoomConvolution {
public:
    explicit RoomConvolution(const Impulse &impulse, float dry = room_dry, float wet = room_wet)
        : dry_(dry), wet_(wet) {
        for (std::size_t partition = 0; partition < partition_count; ++partition) {
            for (std::size_t i = 0; i < block_size; ++i)
                scratch_[i] = impulse[partition * block_size + i];
            forward(impulse_[partition]);
        }
    }

    StereoFrame process(StereoFrame input) {
        const StereoFrame output{
            input.left * dry_ + left_.output[frame_offset_] * wet_,
            input.right * dry_ + right_.output[frame_offset_] * wet_
        };
        left_.input[frame_offset_] = input.left;
        right_.input[frame_offset_] = input.right;
        if (++frame_offset_ == block_size) {
            finish_block(left_);
            finish_block(right_);
            block_offset_ = (block_offset_ + 1) % partition_count;
            frame_offset_ = 0;
        }
        return output;
    }

private:
    struct Channel {
        SpectralHistory history{};
        std::array<float, block_size> input{};
        std::array<float, block_size> output{};
        std::array<float, block_size> overlap{};
    };

    const float dry_;
    const float wet_;
    Fft fft_;
    SpectralHistory impulse_{};
    Channel left_;
    Channel right_;
    FftFrame scratch_{};
    std::size_t frame_offset_ = 0;
    std::size_t block_offset_ = 0;

    void forward(Spectrum &spectrum) {
        for (std::size_t i = block_size; i < fft_size; ++i)
            scratch_[i] = {};
        fft_.transform(scratch_, false);
        for (std::size_t bin = 0; bin < spectrum_bins; ++bin)
            spectrum[bin] = scratch_[bin];
    }

    void finish_block(Channel &channel) {
        for (std::size_t i = 0; i < block_size; ++i)
            scratch_[i] = channel.input[i];
        forward(channel.history[block_offset_]);
        sum_partitions(channel.history);
        fft_.transform(scratch_, true);

        // The wet signal is emitted during the next hop. The dry path has no block delay.
        for (std::size_t i = 0; i < block_size; ++i) {
            channel.output[i] = scratch_[i].real() + channel.overlap[i];
            channel.overlap[i] = scratch_[i + block_size].real();
        }
    }

    void sum_partitions(const SpectralHistory &history) {
        scratch_.fill({});
        auto delay = block_offset_;
        for (const auto &transfer : impulse_) {
            const auto &signal = history[delay];
            for (std::size_t bin = 0; bin < spectrum_bins; ++bin)
                scratch_[bin] += signal[bin] * transfer[bin];
            delay = delay == 0 ? partition_count - 1 : delay - 1;
        }
        for (std::size_t bin = 1; bin < block_size; ++bin)
            scratch_[fft_size - bin] = std::conj(scratch_[bin]);
    }
};

} // namespace watcher::audio
