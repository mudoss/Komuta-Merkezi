#pragma once
// ---------------- Vulkan ----------------
// Oyunun sunacağı görüntünün üstüne ayrı bir render pass ile çizer. Windows'a bağlı değildir.
#ifndef VK_NO_PROTOTYPES
#define VK_NO_PROTOTYPES
#endif
#include <vulkan/vulkan.h>
#include <vulkan/vk_layer.h>
#include <string.h>
#include <vector>
#include "osd_geom.h"
#include "../vulkan/osd_spv.h"

#define GK_VK_FUNCS(X) \
    X(CreateRenderPass) X(DestroyRenderPass) X(CreateShaderModule) X(DestroyShaderModule) X(CreatePipelineLayout) X(DestroyPipelineLayout) \
    X(CreateGraphicsPipelines) X(DestroyPipeline) X(CreateDescriptorSetLayout) X(DestroyDescriptorSetLayout) X(CreateDescriptorPool) \
    X(DestroyDescriptorPool) X(AllocateDescriptorSets) X(UpdateDescriptorSets) X(CreateSampler) X(DestroySampler) X(CreateImage) X(DestroyImage) \
    X(GetImageMemoryRequirements) X(BindImageMemory) X(CreateImageView) X(DestroyImageView) X(CreateBuffer) X(DestroyBuffer) \
    X(GetBufferMemoryRequirements) X(BindBufferMemory) X(AllocateMemory) X(FreeMemory) X(MapMemory) X(CreateFramebuffer) X(DestroyFramebuffer) \
    X(CreateCommandPool) X(DestroyCommandPool) X(AllocateCommandBuffers) X(ResetCommandBuffer) X(BeginCommandBuffer) X(EndCommandBuffer) \
    X(CreateFence) X(DestroyFence) X(WaitForFences) X(ResetFences) X(CreateSemaphore) X(DestroySemaphore) X(QueueSubmit) \
    X(CmdPipelineBarrier) X(CmdCopyBufferToImage) X(CmdBeginRenderPass) X(CmdEndRenderPass) X(CmdBindPipeline) X(CmdBindDescriptorSets) \
    X(CmdBindVertexBuffers) X(CmdSetViewport) X(CmdSetScissor) X(CmdPushConstants) X(CmdDraw)

struct VkOsdDevice {
    VkDevice device = VK_NULL_HANDLE;
    VkPhysicalDeviceMemoryProperties memory = {};
    PFN_vkSetDeviceLoaderData setLoaderData = nullptr;   // katmanın ayırdığı komut tamponları için
#define X(n) PFN_vk##n n = nullptr;
    GK_VK_FUNCS(X)
#undef X
    bool Load(VkDevice d, PFN_vkGetDeviceProcAddr gdpa) {
        device = d; bool ok = true;
#define X(n) n = (PFN_vk##n)gdpa(d, "vk" #n); ok = ok && n;
        GK_VK_FUNCS(X)
#undef X
        return ok;
    }
};

// Bir takas zinciri için kaynaklar.
class VkOsdSwapchain {
    struct Frame {
        VkImageView view = VK_NULL_HANDLE; VkFramebuffer fb = VK_NULL_HANDLE; VkCommandBuffer cmd = VK_NULL_HANDLE;
        VkFence fence = VK_NULL_HANDLE; VkSemaphore done = VK_NULL_HANDLE; VkBuffer vb = VK_NULL_HANDLE;
        VkDeviceMemory vbMem = VK_NULL_HANDLE; void* map = nullptr;
    };
    VkOsdDevice* d_ = nullptr;
    VkExtent2D extent_ = {}; int srgb_ = 0; uint32_t family_ = 0;
    VkImageLayout layout_ = VK_IMAGE_LAYOUT_UNDEFINED;
    std::vector<Frame> frames_;
    VkRenderPass pass_ = VK_NULL_HANDLE; VkDescriptorSetLayout setLayout_ = VK_NULL_HANDLE; VkPipelineLayout pipeLayout_ = VK_NULL_HANDLE;
    VkPipeline pipe_ = VK_NULL_HANDLE; VkDescriptorPool descPool_ = VK_NULL_HANDLE; VkDescriptorSet set_ = VK_NULL_HANDLE;
    VkSampler sampler_ = VK_NULL_HANDLE; VkImage atlas_ = VK_NULL_HANDLE; VkDeviceMemory atlasMem_ = VK_NULL_HANDLE;
    VkImageView atlasView_ = VK_NULL_HANDLE; VkBuffer staging_ = VK_NULL_HANDLE; VkDeviceMemory stagingMem_ = VK_NULL_HANDLE;
    void* stagingMap_ = nullptr; VkCommandPool cmdPool_ = VK_NULL_HANDLE;
    int version_ = 0; bool atlasReady_ = false, ok_ = false;

    uint32_t MemoryType(uint32_t bits, VkMemoryPropertyFlags want) const {
        for (uint32_t i = 0; i < d_->memory.memoryTypeCount; i++)
            if ((bits & (1u << i)) && (d_->memory.memoryTypes[i].propertyFlags & want) == want) return i;
        return UINT32_MAX;
    }
    bool Allocate(const VkMemoryRequirements& r, VkMemoryPropertyFlags want, VkDeviceMemory* out) {
        VkMemoryAllocateInfo a = { VK_STRUCTURE_TYPE_MEMORY_ALLOCATE_INFO };
        a.allocationSize = r.size; a.memoryTypeIndex = MemoryType(r.memoryTypeBits, want);
        return a.memoryTypeIndex != UINT32_MAX && d_->AllocateMemory(d_->device, &a, nullptr, out) == VK_SUCCESS;
    }
    bool HostBuffer(VkDeviceSize size, VkBufferUsageFlags usage, VkBuffer* buf, VkDeviceMemory* mem, void** map) {
        VkBufferCreateInfo b = { VK_STRUCTURE_TYPE_BUFFER_CREATE_INFO };
        b.size = size; b.usage = usage;
        if (d_->CreateBuffer(d_->device, &b, nullptr, buf) != VK_SUCCESS) return false;
        VkMemoryRequirements r; d_->GetBufferMemoryRequirements(d_->device, *buf, &r);
        return Allocate(r, VK_MEMORY_PROPERTY_HOST_VISIBLE_BIT | VK_MEMORY_PROPERTY_HOST_COHERENT_BIT, mem)
            && d_->BindBufferMemory(d_->device, *buf, *mem, 0) == VK_SUCCESS
            && d_->MapMemory(d_->device, *mem, 0, VK_WHOLE_SIZE, 0, map) == VK_SUCCESS;
    }
    VkImageView View(VkImage image, VkFormat format) {
        VkImageViewCreateInfo v = { VK_STRUCTURE_TYPE_IMAGE_VIEW_CREATE_INFO };
        v.image = image; v.viewType = VK_IMAGE_VIEW_TYPE_2D; v.format = format;
        v.subresourceRange = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 };
        VkImageView out = VK_NULL_HANDLE; d_->CreateImageView(d_->device, &v, nullptr, &out);
        return out;
    }
    VkShaderModule Shader(const uint32_t* code, size_t bytes) {
        VkShaderModuleCreateInfo s = { VK_STRUCTURE_TYPE_SHADER_MODULE_CREATE_INFO };
        s.codeSize = bytes; s.pCode = code;
        VkShaderModule m = VK_NULL_HANDLE; d_->CreateShaderModule(d_->device, &s, nullptr, &m);
        return m;
    }
    bool BuildPipeline(VkFormat format) {
        VkAttachmentDescription at = {};
        at.format = format; at.samples = VK_SAMPLE_COUNT_1_BIT;
        at.loadOp = VK_ATTACHMENT_LOAD_OP_LOAD; at.storeOp = VK_ATTACHMENT_STORE_OP_STORE;   // oyunun karesi korunur
        at.stencilLoadOp = VK_ATTACHMENT_LOAD_OP_DONT_CARE; at.stencilStoreOp = VK_ATTACHMENT_STORE_OP_DONT_CARE;
        at.initialLayout = at.finalLayout = layout_;
        VkAttachmentReference ref = { 0, VK_IMAGE_LAYOUT_COLOR_ATTACHMENT_OPTIMAL };
        VkSubpassDescription sub = {}; sub.pipelineBindPoint = VK_PIPELINE_BIND_POINT_GRAPHICS; sub.colorAttachmentCount = 1; sub.pColorAttachments = &ref;
        VkSubpassDependency dep = {};
        dep.srcSubpass = VK_SUBPASS_EXTERNAL;
        dep.srcStageMask = dep.dstStageMask = VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT;
        dep.dstAccessMask = VK_ACCESS_COLOR_ATTACHMENT_READ_BIT | VK_ACCESS_COLOR_ATTACHMENT_WRITE_BIT;
        VkRenderPassCreateInfo rp = { VK_STRUCTURE_TYPE_RENDER_PASS_CREATE_INFO };
        rp.attachmentCount = 1; rp.pAttachments = &at; rp.subpassCount = 1; rp.pSubpasses = &sub; rp.dependencyCount = 1; rp.pDependencies = &dep;
        if (d_->CreateRenderPass(d_->device, &rp, nullptr, &pass_) != VK_SUCCESS) return false;

        VkDescriptorSetLayoutBinding bind = { 0, VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, 1, VK_SHADER_STAGE_FRAGMENT_BIT, nullptr };
        VkDescriptorSetLayoutCreateInfo sl = { VK_STRUCTURE_TYPE_DESCRIPTOR_SET_LAYOUT_CREATE_INFO };
        sl.bindingCount = 1; sl.pBindings = &bind;
        if (d_->CreateDescriptorSetLayout(d_->device, &sl, nullptr, &setLayout_) != VK_SUCCESS) return false;
        VkPushConstantRange push = { VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof(int) };
        VkPipelineLayoutCreateInfo pl = { VK_STRUCTURE_TYPE_PIPELINE_LAYOUT_CREATE_INFO };
        pl.setLayoutCount = 1; pl.pSetLayouts = &setLayout_; pl.pushConstantRangeCount = 1; pl.pPushConstantRanges = &push;
        if (d_->CreatePipelineLayout(d_->device, &pl, nullptr, &pipeLayout_) != VK_SUCCESS) return false;

        VkShaderModule vs = Shader(kOsdVert, sizeof(kOsdVert)), fs = Shader(kOsdFrag, sizeof(kOsdFrag));
        VkPipelineShaderStageCreateInfo st[2] = {};
        for (int i = 0; i < 2; i++) { st[i].sType = VK_STRUCTURE_TYPE_PIPELINE_SHADER_STAGE_CREATE_INFO; st[i].pName = "main"; }
        st[0].stage = VK_SHADER_STAGE_VERTEX_BIT; st[0].module = vs;
        st[1].stage = VK_SHADER_STAGE_FRAGMENT_BIT; st[1].module = fs;
        VkVertexInputBindingDescription vb = { 0, sizeof(OsdVertex), VK_VERTEX_INPUT_RATE_VERTEX };
        const VkVertexInputAttributeDescription va[3] = {
            { 0, 0, VK_FORMAT_R32G32_SFLOAT, 0 }, { 1, 0, VK_FORMAT_R32G32_SFLOAT, 8 }, { 2, 0, VK_FORMAT_B8G8R8A8_UNORM, 16 } };
        VkPipelineVertexInputStateCreateInfo vi = { VK_STRUCTURE_TYPE_PIPELINE_VERTEX_INPUT_STATE_CREATE_INFO };
        vi.vertexBindingDescriptionCount = 1; vi.pVertexBindingDescriptions = &vb; vi.vertexAttributeDescriptionCount = 3; vi.pVertexAttributeDescriptions = va;
        VkPipelineInputAssemblyStateCreateInfo ia = { VK_STRUCTURE_TYPE_PIPELINE_INPUT_ASSEMBLY_STATE_CREATE_INFO };
        ia.topology = VK_PRIMITIVE_TOPOLOGY_TRIANGLE_LIST;
        VkPipelineViewportStateCreateInfo vp = { VK_STRUCTURE_TYPE_PIPELINE_VIEWPORT_STATE_CREATE_INFO };
        vp.viewportCount = vp.scissorCount = 1;
        VkPipelineRasterizationStateCreateInfo rs = { VK_STRUCTURE_TYPE_PIPELINE_RASTERIZATION_STATE_CREATE_INFO };
        rs.polygonMode = VK_POLYGON_MODE_FILL; rs.cullMode = VK_CULL_MODE_NONE; rs.lineWidth = 1;
        VkPipelineMultisampleStateCreateInfo ms = { VK_STRUCTURE_TYPE_PIPELINE_MULTISAMPLE_STATE_CREATE_INFO };
        ms.rasterizationSamples = VK_SAMPLE_COUNT_1_BIT;
        VkPipelineColorBlendAttachmentState ba = {};
        ba.blendEnable = VK_TRUE;
        ba.srcColorBlendFactor = ba.srcAlphaBlendFactor = VK_BLEND_FACTOR_ONE;
        ba.dstColorBlendFactor = ba.dstAlphaBlendFactor = VK_BLEND_FACTOR_ONE_MINUS_SRC_ALPHA;
        ba.colorWriteMask = 0xF;
        VkPipelineColorBlendStateCreateInfo cb = { VK_STRUCTURE_TYPE_PIPELINE_COLOR_BLEND_STATE_CREATE_INFO };
        cb.attachmentCount = 1; cb.pAttachments = &ba;
        const VkDynamicState dyn[2] = { VK_DYNAMIC_STATE_VIEWPORT, VK_DYNAMIC_STATE_SCISSOR };
        VkPipelineDynamicStateCreateInfo ds = { VK_STRUCTURE_TYPE_PIPELINE_DYNAMIC_STATE_CREATE_INFO };
        ds.dynamicStateCount = 2; ds.pDynamicStates = dyn;
        VkGraphicsPipelineCreateInfo gp = { VK_STRUCTURE_TYPE_GRAPHICS_PIPELINE_CREATE_INFO };
        gp.stageCount = 2; gp.pStages = st; gp.pVertexInputState = &vi; gp.pInputAssemblyState = &ia; gp.pViewportState = &vp;
        gp.pRasterizationState = &rs; gp.pMultisampleState = &ms; gp.pColorBlendState = &cb; gp.pDynamicState = &ds;
        gp.layout = pipeLayout_; gp.renderPass = pass_;
        const bool ok = vs && fs && d_->CreateGraphicsPipelines(d_->device, VK_NULL_HANDLE, 1, &gp, nullptr, &pipe_) == VK_SUCCESS;
        if (vs) d_->DestroyShaderModule(d_->device, vs, nullptr);
        if (fs) d_->DestroyShaderModule(d_->device, fs, nullptr);
        return ok;
    }
    bool BuildAtlas() {
        VkImageCreateInfo i = { VK_STRUCTURE_TYPE_IMAGE_CREATE_INFO };
        i.imageType = VK_IMAGE_TYPE_2D; i.format = VK_FORMAT_B8G8R8A8_UNORM; i.extent = { GK_ATLAS, GK_ATLAS, 1 };
        i.mipLevels = i.arrayLayers = 1; i.samples = VK_SAMPLE_COUNT_1_BIT;
        i.usage = VK_IMAGE_USAGE_SAMPLED_BIT | VK_IMAGE_USAGE_TRANSFER_DST_BIT;
        if (d_->CreateImage(d_->device, &i, nullptr, &atlas_) != VK_SUCCESS) return false;
        VkMemoryRequirements r; d_->GetImageMemoryRequirements(d_->device, atlas_, &r);
        if (!Allocate(r, VK_MEMORY_PROPERTY_DEVICE_LOCAL_BIT, &atlasMem_) || d_->BindImageMemory(d_->device, atlas_, atlasMem_, 0) != VK_SUCCESS) return false;
        atlasView_ = View(atlas_, VK_FORMAT_B8G8R8A8_UNORM);
        VkSamplerCreateInfo s = { VK_STRUCTURE_TYPE_SAMPLER_CREATE_INFO };
        s.addressModeU = s.addressModeV = s.addressModeW = VK_SAMPLER_ADDRESS_MODE_CLAMP_TO_EDGE;   // süzme: en yakın
        if (!atlasView_ || d_->CreateSampler(d_->device, &s, nullptr, &sampler_) != VK_SUCCESS) return false;
        VkDescriptorPoolSize ps = { VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER, 1 };
        VkDescriptorPoolCreateInfo dp = { VK_STRUCTURE_TYPE_DESCRIPTOR_POOL_CREATE_INFO };
        dp.maxSets = 1; dp.poolSizeCount = 1; dp.pPoolSizes = &ps;
        if (d_->CreateDescriptorPool(d_->device, &dp, nullptr, &descPool_) != VK_SUCCESS) return false;
        VkDescriptorSetAllocateInfo da = { VK_STRUCTURE_TYPE_DESCRIPTOR_SET_ALLOCATE_INFO };
        da.descriptorPool = descPool_; da.descriptorSetCount = 1; da.pSetLayouts = &setLayout_;
        if (d_->AllocateDescriptorSets(d_->device, &da, &set_) != VK_SUCCESS) return false;
        VkDescriptorImageInfo ii = { sampler_, atlasView_, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL };
        VkWriteDescriptorSet w = { VK_STRUCTURE_TYPE_WRITE_DESCRIPTOR_SET };
        w.dstSet = set_; w.descriptorCount = 1; w.descriptorType = VK_DESCRIPTOR_TYPE_COMBINED_IMAGE_SAMPLER; w.pImageInfo = &ii;
        d_->UpdateDescriptorSets(d_->device, 1, &w, 0, nullptr);
        return HostBuffer((VkDeviceSize)GK_ATLAS * GK_ATLAS * 4, VK_BUFFER_USAGE_TRANSFER_SRC_BIT, &staging_, &stagingMem_, &stagingMap_);
    }
    void Barrier(VkCommandBuffer c, VkImageLayout from, VkImageLayout to, VkAccessFlags src, VkAccessFlags dst, VkPipelineStageFlags a, VkPipelineStageFlags b) {
        VkImageMemoryBarrier m = { VK_STRUCTURE_TYPE_IMAGE_MEMORY_BARRIER };
        m.oldLayout = from; m.newLayout = to; m.srcAccessMask = src; m.dstAccessMask = dst;
        m.srcQueueFamilyIndex = m.dstQueueFamilyIndex = VK_QUEUE_FAMILY_IGNORED;
        m.image = atlas_; m.subresourceRange = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 1, 0, 1 };
        d_->CmdPipelineBarrier(c, a, b, 0, 0, nullptr, 0, nullptr, 1, &m);
    }

public:
    // layout: görüntünün sunum anındaki düzeni (oyunda PRESENT_SRC_KHR).
    bool Init(VkOsdDevice* d, const VkImage* images, uint32_t count, VkFormat format, VkExtent2D extent, uint32_t family, VkImageLayout layout) {
        d_ = d; extent_ = extent; family_ = family; layout_ = layout;
        srgb_ = format == VK_FORMAT_B8G8R8A8_SRGB || format == VK_FORMAT_R8G8B8A8_SRGB || format == VK_FORMAT_A8B8G8R8_SRGB_PACK32;
        if (!BuildPipeline(format) || !BuildAtlas()) return false;
        VkCommandPoolCreateInfo cp = { VK_STRUCTURE_TYPE_COMMAND_POOL_CREATE_INFO };
        cp.flags = VK_COMMAND_POOL_CREATE_RESET_COMMAND_BUFFER_BIT; cp.queueFamilyIndex = family;
        if (d_->CreateCommandPool(d_->device, &cp, nullptr, &cmdPool_) != VK_SUCCESS) return false;
        frames_.resize(count);
        for (uint32_t i = 0; i < count; i++) {
            Frame& f = frames_[i];
            f.view = View(images[i], format);
            VkFramebufferCreateInfo fb = { VK_STRUCTURE_TYPE_FRAMEBUFFER_CREATE_INFO };
            fb.renderPass = pass_; fb.attachmentCount = 1; fb.pAttachments = &f.view; fb.width = extent.width; fb.height = extent.height; fb.layers = 1;
            VkCommandBufferAllocateInfo ca = { VK_STRUCTURE_TYPE_COMMAND_BUFFER_ALLOCATE_INFO };
            ca.commandPool = cmdPool_; ca.level = VK_COMMAND_BUFFER_LEVEL_PRIMARY; ca.commandBufferCount = 1;
            VkFenceCreateInfo fc = { VK_STRUCTURE_TYPE_FENCE_CREATE_INFO }; fc.flags = VK_FENCE_CREATE_SIGNALED_BIT;
            VkSemaphoreCreateInfo sc = { VK_STRUCTURE_TYPE_SEMAPHORE_CREATE_INFO };
            if (!f.view || d_->CreateFramebuffer(d_->device, &fb, nullptr, &f.fb) != VK_SUCCESS
                || d_->AllocateCommandBuffers(d_->device, &ca, &f.cmd) != VK_SUCCESS
                || d_->CreateFence(d_->device, &fc, nullptr, &f.fence) != VK_SUCCESS
                || d_->CreateSemaphore(d_->device, &sc, nullptr, &f.done) != VK_SUCCESS
                || !HostBuffer(GK_VERTS_MAX * sizeof(OsdVertex), VK_BUFFER_USAGE_VERTEX_BUFFER_BIT, &f.vb, &f.vbMem, &f.map)) return false;
            if (d_->setLoaderData) d_->setLoaderData(d_->device, f.cmd);
        }
        return ok_ = true;
    }
    uint32_t Family() const { return family_; }
    VkExtent2D Extent() const { return extent_; }

    // Başarılıysa sunumun beklemesi gereken semaforu döndürür; aksi halde VK_NULL_HANDLE (oyun aynen devam eder).
    VkSemaphore Draw(VkQueue queue, uint32_t index, const OsdScene* s, uint32_t waitCount, const VkSemaphore* waits) {
        if (!ok_ || !s || s->verts.empty() || index >= frames_.size()) return VK_NULL_HANDLE;
        Frame& f = frames_[index];
        if (d_->WaitForFences(d_->device, 1, &f.fence, VK_TRUE, 100000000ull) != VK_SUCCESS) return VK_NULL_HANDLE;
        const bool upload = version_ != s->atlasVersion;
        if (upload)                                            // eski yükleme bitmeden tampona yazma
            for (Frame& o : frames_)
                if (d_->WaitForFences(d_->device, 1, &o.fence, VK_TRUE, 100000000ull) != VK_SUCCESS) return VK_NULL_HANDLE;
        OsdVertex* out = (OsdVertex*)f.map;
        for (size_t i = 0; i < s->verts.size(); i++) {
            OsdVertex v = s->verts[i];
            v.x = v.x * 2.0f / extent_.width - 1.0f; v.y = v.y * 2.0f / extent_.height - 1.0f;   // Vulkan'da y aşağı
            out[i] = v;
        }
        VkCommandBufferBeginInfo bi = { VK_STRUCTURE_TYPE_COMMAND_BUFFER_BEGIN_INFO };
        bi.flags = VK_COMMAND_BUFFER_USAGE_ONE_TIME_SUBMIT_BIT;
        if (d_->ResetCommandBuffer(f.cmd, 0) != VK_SUCCESS || d_->BeginCommandBuffer(f.cmd, &bi) != VK_SUCCESS) return VK_NULL_HANDLE;
        if (upload) {
            memcpy(stagingMap_, s->atlas, (size_t)GK_ATLAS * GK_ATLAS * 4);
            Barrier(f.cmd, atlasReady_ ? VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL : VK_IMAGE_LAYOUT_UNDEFINED, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL,
                    atlasReady_ ? VK_ACCESS_SHADER_READ_BIT : 0, VK_ACCESS_TRANSFER_WRITE_BIT,
                    VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT);
            VkBufferImageCopy copy = {};
            copy.imageSubresource = { VK_IMAGE_ASPECT_COLOR_BIT, 0, 0, 1 }; copy.imageExtent = { GK_ATLAS, GK_ATLAS, 1 };
            d_->CmdCopyBufferToImage(f.cmd, staging_, atlas_, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, 1, &copy);
            Barrier(f.cmd, VK_IMAGE_LAYOUT_TRANSFER_DST_OPTIMAL, VK_IMAGE_LAYOUT_SHADER_READ_ONLY_OPTIMAL,
                    VK_ACCESS_TRANSFER_WRITE_BIT, VK_ACCESS_SHADER_READ_BIT, VK_PIPELINE_STAGE_TRANSFER_BIT, VK_PIPELINE_STAGE_FRAGMENT_SHADER_BIT);
        }
        VkRenderPassBeginInfo rb = { VK_STRUCTURE_TYPE_RENDER_PASS_BEGIN_INFO };
        rb.renderPass = pass_; rb.framebuffer = f.fb; rb.renderArea.extent = extent_;
        d_->CmdBeginRenderPass(f.cmd, &rb, VK_SUBPASS_CONTENTS_INLINE);
        d_->CmdBindPipeline(f.cmd, VK_PIPELINE_BIND_POINT_GRAPHICS, pipe_);
        d_->CmdBindDescriptorSets(f.cmd, VK_PIPELINE_BIND_POINT_GRAPHICS, pipeLayout_, 0, 1, &set_, 0, nullptr);
        VkViewport view = { 0, 0, (float)extent_.width, (float)extent_.height, 0, 1 };
        VkRect2D scissor = { { 0, 0 }, extent_ };
        d_->CmdSetViewport(f.cmd, 0, 1, &view); d_->CmdSetScissor(f.cmd, 0, 1, &scissor);
        d_->CmdPushConstants(f.cmd, pipeLayout_, VK_SHADER_STAGE_FRAGMENT_BIT, 0, sizeof(int), &srgb_);
        const VkDeviceSize offset = 0;
        d_->CmdBindVertexBuffers(f.cmd, 0, 1, &f.vb, &offset);
        d_->CmdDraw(f.cmd, (uint32_t)s->verts.size(), 1, 0, 0);
        d_->CmdEndRenderPass(f.cmd);
        if (d_->EndCommandBuffer(f.cmd) != VK_SUCCESS) return VK_NULL_HANDLE;
        std::vector<VkPipelineStageFlags> stages(waitCount, VK_PIPELINE_STAGE_COLOR_ATTACHMENT_OUTPUT_BIT);
        VkSubmitInfo si = { VK_STRUCTURE_TYPE_SUBMIT_INFO };
        si.waitSemaphoreCount = waitCount; si.pWaitSemaphores = waits; si.pWaitDstStageMask = stages.data();
        si.commandBufferCount = 1; si.pCommandBuffers = &f.cmd; si.signalSemaphoreCount = 1; si.pSignalSemaphores = &f.done;
        d_->ResetFences(d_->device, 1, &f.fence);
        if (d_->QueueSubmit(queue, 1, &si, f.fence) != VK_SUCCESS) { ok_ = false; return VK_NULL_HANDLE; }
        if (upload) { version_ = s->atlasVersion; atlasReady_ = true; }
        return f.done;
    }

    void Destroy() {
        if (!d_) return;
        const VkDevice v = d_->device;
        for (Frame& f : frames_) {
            if (f.fence) { if (ok_) d_->WaitForFences(v, 1, &f.fence, VK_TRUE, 500000000ull); d_->DestroyFence(v, f.fence, nullptr); }
            if (f.done) d_->DestroySemaphore(v, f.done, nullptr);
            if (f.vb) d_->DestroyBuffer(v, f.vb, nullptr);
            if (f.vbMem) d_->FreeMemory(v, f.vbMem, nullptr);
            if (f.fb) d_->DestroyFramebuffer(v, f.fb, nullptr);
            if (f.view) d_->DestroyImageView(v, f.view, nullptr);
        }
        frames_.clear();
        if (cmdPool_) d_->DestroyCommandPool(v, cmdPool_, nullptr);
        if (staging_) d_->DestroyBuffer(v, staging_, nullptr);
        if (stagingMem_) d_->FreeMemory(v, stagingMem_, nullptr);
        if (sampler_) d_->DestroySampler(v, sampler_, nullptr);
        if (atlasView_) d_->DestroyImageView(v, atlasView_, nullptr);
        if (atlas_) d_->DestroyImage(v, atlas_, nullptr);
        if (atlasMem_) d_->FreeMemory(v, atlasMem_, nullptr);
        if (descPool_) d_->DestroyDescriptorPool(v, descPool_, nullptr);
        if (pipe_) d_->DestroyPipeline(v, pipe_, nullptr);
        if (pipeLayout_) d_->DestroyPipelineLayout(v, pipeLayout_, nullptr);
        if (setLayout_) d_->DestroyDescriptorSetLayout(v, setLayout_, nullptr);
        if (pass_) d_->DestroyRenderPass(v, pass_, nullptr);
        *this = VkOsdSwapchain();
    }
};
