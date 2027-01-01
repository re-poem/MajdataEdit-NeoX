using FFmpeg.AutoGen;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace MajdataEdit_NeoX.Models.Track;

internal static unsafe class FFmpegCutTranscoder
{
    private const int SampleRate = 44100;
    private const int AudioFrameSize = 1152;
    private static readonly AVRational VideoTimeBase = new() { num = 1, den = 90000 };

    public static void Run(string input, string output, bool video, IReadOnlyList<CutExport.CutInterval> kept,
        double padding, CancellationToken token)
    {
        System.Runtime.CompilerServices.RuntimeHelpers.RunClassConstructor(typeof(FFmpegAudio).TypeHandle);
        if (!video)
        {
            EncodeAudio(input, output, kept, padding, token);
            return;
        }

        Exception? lastError = null;
        foreach (var encoder in new[] { "h264_nvenc", "h264_qsv", "h264_amf", "h264_videotoolbox", "libx264" })
        {
            token.ThrowIfCancellationRequested();
            if (ffmpeg.avcodec_find_encoder_by_name(encoder) is null) continue;
            try
            {
                EncodeVideo(input, output, kept, padding, encoder, token);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (encoder != "libx264")
            {
                lastError = ex;
                if (File.Exists(output)) File.Delete(output);
            }
        }
        throw lastError ?? new InvalidOperationException("No usable H.264 encoder is available.");
    }

    private static void EncodeAudio(string input, string output, IReadOnlyList<CutExport.CutInterval> kept,
        double padding, CancellationToken token)
    {
        // Preview and export share the same native decoder; only the MP3 encoder is export-specific.
        var samples = FFmpegAudio.ReadPcm(input, SampleRate);
        AVFormatContext* target = null;
        AVCodecContext* encoder = null;
        AVFrame* frame = null;
        AVPacket* packet = null;
        var completed = false;
        try
        {
            var codec = ffmpeg.avcodec_find_encoder_by_name("libmp3lame");
            if (codec is null) throw new InvalidOperationException("MP3 encoder is not available.");
            encoder = ffmpeg.avcodec_alloc_context3(codec);
            if (encoder is null) throw new OutOfMemoryException();
            encoder->sample_rate = SampleRate;
            encoder->sample_fmt = AVSampleFormat.AV_SAMPLE_FMT_FLTP;
            encoder->time_base = new AVRational { num = 1, den = SampleRate };
            encoder->bit_rate = 192000;
            ffmpeg.av_channel_layout_default(&encoder->ch_layout, 1);
            OpenOutput(output, encoder, codec, &target, out var stream);
            frame = ffmpeg.av_frame_alloc();
            packet = ffmpeg.av_packet_alloc();
            if (frame is null || packet is null) throw new OutOfMemoryException();
            frame->format = (int)encoder->sample_fmt;
            frame->sample_rate = SampleRate;
            frame->nb_samples = encoder->frame_size > 0 ? encoder->frame_size : AudioFrameSize;
            Check(ffmpeg.av_channel_layout_copy(&frame->ch_layout, &encoder->ch_layout));
            Check(ffmpeg.av_frame_get_buffer(frame, 0));

            var position = 0L;
            var silence = Math.Max(0L, (long)Math.Round(padding * SampleRate));
            var interval = 0;
            var cursor = kept.Count > 0 ? (long)Math.Round(kept[0].Start * SampleRate) : 0;
            var end = kept.Count > 0 ? (long)Math.Round(kept[0].End * SampleRate) : 0;
            var total = silence;
            foreach (var cut in kept)
                total += Math.Max(0L, (long)Math.Round(cut.End * SampleRate) - (long)Math.Round(cut.Start * SampleRate));

            while (position < total)
            {
                token.ThrowIfCancellationRequested();
                Check(ffmpeg.av_frame_make_writable(frame));
                var data = (float*)frame->data[0];
                for (var i = 0; i < frame->nb_samples; i++)
                {
                    if (position + i >= total) { data[i] = 0; continue; }
                    if (position + i < silence) { data[i] = 0; continue; }
                    while (interval < kept.Count && cursor >= end)
                    {
                        interval++;
                        if (interval < kept.Count)
                        {
                            cursor = (long)Math.Round(kept[interval].Start * SampleRate);
                            end = (long)Math.Round(kept[interval].End * SampleRate);
                        }
                    }
                    data[i] = interval < kept.Count && cursor < samples.LongLength ? samples[(int)cursor++] / 32768f : 0;
                }
                frame->pts = position;
                WriteFrame(frame, encoder, packet, target, stream);
                position += frame->nb_samples;
            }
            WriteFrame(null, encoder, packet, target, stream);
            token.ThrowIfCancellationRequested();
            Check(ffmpeg.av_write_trailer(target));
            completed = true;
        }
        finally
        {
            if (packet is not null) ffmpeg.av_packet_free(&packet);
            if (frame is not null) ffmpeg.av_frame_free(&frame);
            if (encoder is not null) ffmpeg.avcodec_free_context(&encoder);
            CloseOutput(target);
            if (!completed && File.Exists(output)) File.Delete(output);
        }
    }

    private static void EncodeVideo(string input, string output, IReadOnlyList<CutExport.CutInterval> kept,
        double padding, string encoderName, CancellationToken token)
    {
        AVFormatContext* source = null;
        AVFormatContext* target = null;
        AVCodecContext* decoder = null;
        AVCodecContext* encoder = null;
        SwsContext* scaler = null;
        AVPacket* inputPacket = null;
        AVPacket* outputPacket = null;
        AVFrame* decoded = null;
        AVFrame* converted = null;
        var completed = false;
        try
        {
            Check(ffmpeg.avformat_open_input(&source, input, null, null));
            Check(ffmpeg.avformat_find_stream_info(source, null));
            var index = ffmpeg.av_find_best_stream(source, AVMediaType.AVMEDIA_TYPE_VIDEO, -1, -1, null, 0);
            Check(index);
            var sourceStream = source->streams[index];
            var decodeCodec = ffmpeg.avcodec_find_decoder(sourceStream->codecpar->codec_id);
            if (decodeCodec is null) throw new InvalidOperationException("Video decoder is not available.");
            decoder = ffmpeg.avcodec_alloc_context3(decodeCodec);
            if (decoder is null) throw new OutOfMemoryException();
            Check(ffmpeg.avcodec_parameters_to_context(decoder, sourceStream->codecpar));
            Check(ffmpeg.avcodec_open2(decoder, decodeCodec, null));
            var codec = ffmpeg.avcodec_find_encoder_by_name(encoderName);
            encoder = ffmpeg.avcodec_alloc_context3(codec);
            if (encoder is null) throw new OutOfMemoryException();
            encoder->width = decoder->width;
            encoder->height = decoder->height;
            encoder->pix_fmt = AVPixelFormat.AV_PIX_FMT_YUV420P;
            encoder->time_base = VideoTimeBase;
            encoder->framerate = ffmpeg.av_guess_frame_rate(source, sourceStream, null);
            if (encoder->framerate.num <= 0 || encoder->framerate.den <= 0)
                encoder->framerate = new AVRational { num = 30, den = 1 };
            encoder->sample_aspect_ratio = decoder->sample_aspect_ratio;
            OpenOutput(output, encoder, codec, &target, out var outputStream);

            inputPacket = ffmpeg.av_packet_alloc();
            outputPacket = ffmpeg.av_packet_alloc();
            decoded = ffmpeg.av_frame_alloc();
            converted = ffmpeg.av_frame_alloc();
            if (inputPacket is null || outputPacket is null || decoded is null || converted is null) throw new OutOfMemoryException();
            converted->format = (int)encoder->pix_fmt;
            converted->width = encoder->width;
            converted->height = encoder->height;
            Check(ffmpeg.av_frame_get_buffer(converted, 32));
            scaler = ffmpeg.sws_getContext(encoder->width, encoder->height, decoder->pix_fmt,
                encoder->width, encoder->height, encoder->pix_fmt, 2, null, null, null); // SWS_BILINEAR
            if (scaler is null) throw new InvalidOperationException("Unable to convert video pixel format.");

            var lastPts = -1L;
            var step = Math.Max(1, ffmpeg.av_rescale_q(1, ffmpeg.av_inv_q(encoder->framerate), VideoTimeBase));
            for (var pts = 0L; pts < padding * VideoTimeBase.den; pts += step)
            {
                token.ThrowIfCancellationRequested();
                Check(ffmpeg.av_frame_make_writable(converted));
                for (var plane = 0; plane < 3; plane++)
                {
                    var height = plane == 0 ? (int)encoder->height : ((int)encoder->height + 1) / 2;
                    var width = plane == 0 ? (int)encoder->width : ((int)encoder->width + 1) / 2;
                    for (var y = 0; y < height; y++)
                        new Span<byte>(converted->data[(uint)plane] + y * converted->linesize[(uint)plane], width)
                            .Fill((byte)(plane == 0 ? 16 : 128));
                }
                converted->pts = pts;
                WriteFrame(converted, encoder, outputPacket, target, outputStream);
                lastPts = pts;
            }

            while (ffmpeg.av_read_frame(source, inputPacket) >= 0)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    if (inputPacket->stream_index != index) continue;
                    Check(ffmpeg.avcodec_send_packet(decoder, inputPacket));
                    DrainVideo(decoder, decoded, converted, scaler, encoder, outputPacket, target,
                        outputStream, sourceStream->time_base, kept, padding, ref lastPts);
                }
                finally { ffmpeg.av_packet_unref(inputPacket); }
            }
            Check(ffmpeg.avcodec_send_packet(decoder, null));
            DrainVideo(decoder, decoded, converted, scaler, encoder, outputPacket, target,
                outputStream, sourceStream->time_base, kept, padding, ref lastPts);
            WriteFrame(null, encoder, outputPacket, target, outputStream);
            token.ThrowIfCancellationRequested();
            Check(ffmpeg.av_write_trailer(target));
            completed = true;
        }
        finally
        {
            if (scaler is not null) ffmpeg.sws_freeContext(scaler);
            if (converted is not null) ffmpeg.av_frame_free(&converted);
            if (decoded is not null) ffmpeg.av_frame_free(&decoded);
            if (outputPacket is not null) ffmpeg.av_packet_free(&outputPacket);
            if (inputPacket is not null) ffmpeg.av_packet_free(&inputPacket);
            if (encoder is not null) ffmpeg.avcodec_free_context(&encoder);
            if (decoder is not null) ffmpeg.avcodec_free_context(&decoder);
            CloseOutput(target);
            if (source is not null) ffmpeg.avformat_close_input(&source);
            if (!completed && File.Exists(output)) File.Delete(output);
        }
    }

    private static void DrainVideo(AVCodecContext* decoder, AVFrame* decoded, AVFrame* converted,
        SwsContext* scaler, AVCodecContext* encoder, AVPacket* packet, AVFormatContext* target,
        AVStream* stream, AVRational sourceTimeBase, IReadOnlyList<CutExport.CutInterval> kept,
        double padding, ref long lastPts)
    {
        while (true)
        {
            var result = ffmpeg.avcodec_receive_frame(decoder, decoded);
            if (result == ffmpeg.AVERROR(ffmpeg.EAGAIN) || result == ffmpeg.AVERROR_EOF) return;
            Check(result);
            try
            {
                var time = decoded->best_effort_timestamp * ffmpeg.av_q2d(sourceTimeBase);
                double destination = padding;
                var selected = false;
                foreach (var span in kept)
                {
                    if (time >= span.Start && time < span.End)
                    {
                        destination += time - span.Start;
                        selected = true;
                        break;
                    }
                    destination += span.End - span.Start;
                }
                if (!selected) continue;
                var pts = (long)Math.Round(destination * VideoTimeBase.den);
                if (pts <= lastPts) continue;
                Check(ffmpeg.av_frame_make_writable(converted));
                Check(ffmpeg.sws_scale(scaler, decoded->data, decoded->linesize, 0, decoded->height,
                    converted->data, converted->linesize));
                converted->pts = pts;
                WriteFrame(converted, encoder, packet, target, stream);
                lastPts = pts;
            }
            finally { ffmpeg.av_frame_unref(decoded); }
        }
    }

    private static void OpenOutput(string path, AVCodecContext* encoder, AVCodec* codec,
        AVFormatContext** output, out AVStream* stream)
    {
        Check(ffmpeg.avformat_alloc_output_context2(output, null, null, path));
        if (*output is null) throw new InvalidOperationException("Unable to create output context.");
        if (((*output)->oformat->flags & ffmpeg.AVFMT_GLOBALHEADER) != 0)
            encoder->flags |= ffmpeg.AV_CODEC_FLAG_GLOBAL_HEADER;
        Check(ffmpeg.avcodec_open2(encoder, codec, null));
        stream = ffmpeg.avformat_new_stream(*output, null);
        if (stream is null) throw new OutOfMemoryException();
        stream->time_base = encoder->time_base;
        Check(ffmpeg.avcodec_parameters_from_context(stream->codecpar, encoder));
        Check(ffmpeg.avio_open(&(*output)->pb, path, ffmpeg.AVIO_FLAG_WRITE));
        Check(ffmpeg.avformat_write_header(*output, null));
    }

    private static void WriteFrame(AVFrame* frame, AVCodecContext* encoder, AVPacket* packet,
        AVFormatContext* output, AVStream* stream)
    {
        Check(ffmpeg.avcodec_send_frame(encoder, frame));
        while (true)
        {
            var result = ffmpeg.avcodec_receive_packet(encoder, packet);
            if (result == ffmpeg.AVERROR(ffmpeg.EAGAIN) || result == ffmpeg.AVERROR_EOF) return;
            Check(result);
            try
            {
                ffmpeg.av_packet_rescale_ts(packet, encoder->time_base, stream->time_base);
                packet->stream_index = stream->index;
                Check(ffmpeg.av_interleaved_write_frame(output, packet));
            }
            finally { ffmpeg.av_packet_unref(packet); }
        }
    }

    private static void CloseOutput(AVFormatContext* output)
    {
        if (output is null) return;
        if (output->pb is not null) ffmpeg.avio_closep(&output->pb);
        ffmpeg.avformat_free_context(output);
    }

    private static void Check(int result)
    {
        if (result >= 0) return;
        var buffer = stackalloc byte[256];
        ffmpeg.av_strerror(result, buffer, 256);
        throw new InvalidOperationException(Marshal.PtrToStringUTF8((IntPtr)buffer) ?? $"FFmpeg error {result}");
    }
}
