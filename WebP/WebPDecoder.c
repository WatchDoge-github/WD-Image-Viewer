#include <stdint.h>
#include <stdlib.h>
#include "webp/decode.h"
#include "webp/demux.h"

static uint8_t* DecodeCanvas(const WebPIterator* frame, int canvas_width, int canvas_height,
                            int max_width, int max_height, int* width, int* height) {
    int output_width = canvas_width;
    int output_height = canvas_height;
    if (canvas_width > max_width || canvas_height > max_height) {
        if ((int64_t)max_width * canvas_height <= (int64_t)max_height * canvas_width) {
            output_width = max_width;
            output_height = (int)(((int64_t)canvas_height * max_width + canvas_width - 1) / canvas_width);
        } else {
            output_width = (int)(((int64_t)canvas_width * max_height + canvas_height - 1) / canvas_height);
            output_height = max_height;
        }
    }

    // BitmapSource.Create accepts a signed 32-bit buffer length.
    if ((int64_t)output_width * output_height > INT32_MAX / 4) return NULL;
    // GIF-like WebP frames can cover only a rectangle of the transparent canvas.
    const int left = (int)((int64_t)frame->x_offset * output_width / canvas_width);
    const int top = (int)((int64_t)frame->y_offset * output_height / canvas_height);
    const int right = (int)(((int64_t)(frame->x_offset + frame->width) * output_width + canvas_width - 1) / canvas_width);
    const int bottom = (int)(((int64_t)(frame->y_offset + frame->height) * output_height + canvas_height - 1) / canvas_height);

    WebPDecoderConfig config;
    if (!WebPInitDecoderConfig(&config)) return NULL;
    config.options.scaled_width = right - left;
    config.options.scaled_height = bottom - top;
    config.options.use_scaling = config.options.scaled_width != frame->width || config.options.scaled_height != frame->height;

    const int stride = output_width * 4;
    const size_t size = (size_t)stride * output_height;
    const size_t offset = (size_t)stride * top + (size_t)left * 4;
    uint8_t* pixels = calloc(1, size);
    if (pixels == NULL) return NULL;

    config.output.colorspace = MODE_BGRA;
    config.output.is_external_memory = 1;
    config.output.u.RGBA.rgba = pixels + offset;
    config.output.u.RGBA.stride = stride;
    config.output.u.RGBA.size = size - offset;
    const VP8StatusCode status = WebPDecode(frame->fragment.bytes, frame->fragment.size, &config);
    WebPFreeDecBuffer(&config.output);
    if (status != VP8_STATUS_OK) {
        free(pixels);
        return NULL;
    }

    *width = output_width;
    *height = output_height;
    return pixels;
}

__declspec(dllexport) uint8_t* DecodeFrameWithSize(const uint8_t* bytes, size_t length, int max_width,
        int max_height, int* width, int* height, int* original_width, int* original_height) {
    if (max_width < 1 || max_height < 1) return NULL;

    const WebPData data = {bytes, length};
    WebPDemuxer* demux = WebPDemux(&data);
    if (demux == NULL) return NULL;

    uint8_t* pixels = NULL;
    WebPIterator frame;
    if (WebPDemuxGetFrame(demux, 1, &frame)) {
        const int canvas_width = (int)WebPDemuxGetI(demux, WEBP_FF_CANVAS_WIDTH);
        const int canvas_height = (int)WebPDemuxGetI(demux, WEBP_FF_CANVAS_HEIGHT);
        *original_width = canvas_width;
        *original_height = canvas_height;
        pixels = DecodeCanvas(&frame, canvas_width, canvas_height, max_width, max_height, width, height);
        WebPDemuxReleaseIterator(&frame);
    }

    WebPDemuxDelete(demux);
    return pixels;
}

__declspec(dllexport) void FreePixels(void* pixels) {
    free(pixels);
}
