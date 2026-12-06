#define NOMINMAX
#include <net.h>
#include <gpu.h>
#include <algorithm>
#include <cstdio>
#include <cstring>
#include <fcntl.h>
#include <io.h>
#include <stdexcept>
#include <string>
#include <vector>

using Bytes = std::vector<unsigned char>;

static void enhance(const ncnn::Net& net, const Bytes& src, Bytes& dst,
                    int w, int h, int scale, int tile, Bytes& pixels)
{
    constexpr int border = 20; // Context for the convolution stack at internal tile boundaries.
    constexpr float normalize[] = {1.f/255, 1.f/255, 1.f/255};
    constexpr float restore[] = {255,255,255};
    constexpr float bias[] = {-0.5f/255, -0.5f/255, -0.5f/255};
    for (int y=0; y<h; y+=tile) {
        for (int x=0; x<w; x+=tile) {
            const int cw=std::min(tile,w-x), ch=std::min(tile,h-y);
            const int left=std::max(0,x-border), top=std::max(0,y-border);
            const int tw=std::min(w,x+cw+border)-left, th=std::min(h,y+ch+border)-top;
            auto in = ncnn::Mat::from_pixels_roi(src.data(), ncnn::Mat::PIXEL_RGB, w,h,left,top,tw,th);
            if (in.empty()) throw std::runtime_error("Tile allocation failed");
            in.substract_mean_normalize(nullptr,normalize);
            auto ex=net.create_extractor();
            ncnn::Mat out;
            if (ex.input("data",in) || ex.extract("output",out) || out.w != tw*scale || out.h != th*scale || out.c != 3)
                throw std::runtime_error("Vulkan model returned an invalid tile");
            out.substract_mean_normalize(bias,restore);
            pixels.resize(size_t(out.w)*out.h*3);
            out.to_pixels(pixels.data(),ncnn::Mat::PIXEL_RGB);
            for (int row=0; row<ch*scale; ++row) {
                size_t from=(size_t((y-top)*scale+row)*out.w+(x-left)*scale)*3;
                size_t to=(size_t(y*scale+row)*w*scale+x*scale)*3;
                std::memcpy(dst.data()+to,pixels.data()+from,size_t(cw)*scale*3);
            }
        }
    }
}

static void run(int w,int h,int scale,const std::wstring& model)
{
    if (w<1 || h<1 || scale<2 || scale>4 || w>16384 || h>16384)
        throw std::runtime_error("Invalid frame dimensions");
    int gpu=ncnn::get_default_gpu_index();
    if (gpu<0 || gpu>=ncnn::get_gpu_count()) throw std::runtime_error("No Vulkan GPU available");
    auto device=ncnn::get_gpu_device(gpu);
    if (!device) throw std::runtime_error("Could not open Vulkan GPU");
    unsigned budget=device->get_heap_budget(); // MiB available to the process.
    const auto& info = ncnn::get_gpu_info(gpu);
    // Benchmarked with the animevideov3 graph on the desktop GeForce RTX 4060.
    const bool desktop4060 = info.vendor_id() == 0x10de && info.device_id() == 0x2882;
    int tile=budget>=2048 ? 384 : budget>=768 ? 256 : 128;
    const bool fullFrame = desktop4060 && budget >= 3072 && std::max(w,h) <= 1280 && std::min(w,h) <= 720;
    if (fullFrame)
        tile = std::max(w,h); // Process up to a 720p frame without overlapping tiles.
    std::fprintf(stderr,"Vulkan: %s, tile %d\n",info.device_name(),tile);
    ncnn::Net net;
    net.set_vulkan_device(gpu);
    net.opt.use_vulkan_compute=true;
    net.opt.num_threads=2;
    if (fullFrame) {
        net.opt.use_winograd_convolution = false;
        // Keep FP16 storage, but avoid the accuracy loss seen with FP16 arithmetic.
        net.opt.use_fp16_arithmetic = false;
    }
    if (net.load_param((model+L".param").c_str()) || net.load_model((model+L".bin").c_str()))
        throw std::runtime_error("Cannot load animevideov3 weights");
    Bytes src(size_t(w)*h*3), dst(src.size()*scale*scale), pixels;
    for (;;) {
        size_t n=std::fread(src.data(),1,src.size(),stdin);
        if (n==0 && std::feof(stdin)) return;
        if (n!=src.size()) throw std::runtime_error("Incomplete RGB frame");
        enhance(net,src,dst,w,h,scale,tile,pixels);
        if (std::fwrite(dst.data(),1,dst.size(),stdout)!=dst.size() || std::fflush(stdout))
            throw std::runtime_error("Cannot write RGB frame");
    }
}

int wmain(int argc,wchar_t** argv)
{
    if(argc!=5) return 2;
    _setmode(_fileno(stdin),_O_BINARY);
    _setmode(_fileno(stdout),_O_BINARY);
    try {
        run(std::stoi(argv[1]),std::stoi(argv[2]),std::stoi(argv[3]),argv[4]);
        ncnn::destroy_gpu_instance(); // Release the Vulkan device before DLL shutdown.
        return 0;
    } catch (const std::exception& e) {
        std::fprintf(stderr,"%s\n",e.what());
        ncnn::destroy_gpu_instance();
        return 1;
    }
}
