#include "hybridclr/metadata/InterpreterImage.h"
#include "hybridclr/metadata/MetadataUtil.h"
#include "hybridclr/interp/InterpreterDefs.h"
#include "vm/Method.h"
#include "hybridclr/interp/transform/MethodIR.h"
#include <vector>
#include <mutex>
#include <unordered_map>
#include <deque>
#include <string>
#include <cstring>
#include <atomic>
#include <algorithm>
#include <cstdio>

extern "C" void hybrid_emit_symbols(const void*,const void*);
namespace hybridclr { namespace metadata {
struct DebugSymbols {
    struct Layout {
        Il2CppMethodHeaderInfo header = {};
        std::vector<Il2CppMethodExecutionContextInfo> entries;
        std::vector<Il2CppMethodScope> scopes;
        std::vector<const char*> names;
        std::vector<unsigned> slots;
        std::vector<const Il2CppType*> types;
        std::deque<std::string> captures;
        std::vector<unsigned> fieldOffsets;
    };
    struct Instance {
        Layout* layout = nullptr;

    };
    struct Method : Instance {
        unsigned firstScope = 0;
        unsigned lastScope = 0;
        std::vector<Il2CppSequencePoint> points;
    };
    PdbSymbolStore* symbols;
    const Il2CppImage* image;
    std::vector<Method> methods;
    std::vector<std::vector<const char*> > files;
    std::vector<Il2CppSequencePointSourceFile> docs;
    std::vector<Il2CppSequencePoint*> byId;
    DebugSymbols* next;
    DebugSymbols(InterpreterImage* source, PdbSymbolStore* pdb) : image(source->GetIl2CppImage()) {
        methods.resize(source->GetMetaReader().GetTableRowNum(TableType::METHOD)+1);
        symbols = pdb;
        unsigned count = pdb->GetMetaReader().GetTableRowNum(TableType::LOCALSCOPE);
        for (unsigned i = 1; i <= count; ++i) {
            unsigned row = pdb->GetMetaReader().ReadLocalScope(i).method;
            if (!row || row >= methods.size()) continue;
            auto& m = methods[row];
            if (!m.firstScope) m.firstScope = i;
            m.lastScope = i;
        }
        files.resize(image->typeCount+1);
        docs.resize(pdb->GetMetaReader().GetTableRowNum(TableType::DOCUMENT)+1);
        for(unsigned t=0;t<image->typeCount;++t) {
            auto type=reinterpret_cast<const Il2CppTypeDefinition*>(source->GetTypeHandleFromRawIndex(t));
            auto& names=files[t+1];
            for(unsigned k=0;k<type->method_count;++k) {
                unsigned row=MetadataIndex::DecodeMetadataIndex(type->methodStart)+k+1;
                if(row>=methods.size()) continue;
                auto data=pdb->GetMethodDataFromCache(0x06000000u|row);
                if(!data) continue;
                auto& pts=methods[row].points;
                pts.reserve(data->sequencePoints.size());
                for(const auto& p:data->sequencePoints) {
                    if(p.line==0xfeefee || !p.document || p.document>=docs.size()) continue;
                    auto& doc=docs[p.document];
                    if(!doc.file) doc.file=pdb->GetDocumentName(p.document);
                    if(!doc.file) continue;
                    if(std::find(names.begin(),names.end(),doc.file)==names.end()) names.push_back(doc.file);
                    pts.push_back({(int)source->EncodeWithIndex(row-1),(int)p.document,(int)p.line,(int)p.endLine,
                        (int)p.column,(int)p.endColumn,(int)p.ilOffset,kSequencePointKind_Normal,0,(int)byId.size()});
                    byId.push_back(&pts.back());
                }
            }
        }
    }
};
}}
using HybridSymbols=hybridclr::metadata::DebugSymbols;
static std::atomic<HybridSymbols*> hybrid_head{nullptr};
static HybridSymbols* hybrid_find(const void* image) {
    for(auto h=hybrid_head.load();h;h=h->next) if(h->image==image) return h;
    return nullptr;
}
int hybrid_has_symbols(const void* image) {return hybrid_find(image)!=nullptr;}
extern "C" Il2CppSequencePointSourceFile* hybrid_source(const void* image,int i) {
    auto h=hybrid_find(image);
    return h && i>=0 && (size_t)i<h->docs.size()? &h->docs[i]:nullptr;
}
static Il2CppSequencePoint* hybrid_by_id(const void* image,size_t id) {
    auto h=hybrid_find(image); return h && id<h->byId.size()?h->byId[id]:nullptr;
}
static const char** hybrid_files(const Il2CppClass* c,int& count) {
    auto h=hybrid_find(c->image); unsigned i=c->token & 0xffffff;
    count=0;if(!h || i>=h->files.size()) return nullptr;
    count=(int)h->files[i].size();return h->files[i].data();
}
static HybridSymbols::Method* hybrid_method(const MethodInfo* m) {
    auto h=hybrid_find(m->klass->image); unsigned i=m->token & 0xffffff;
    return h && i<h->methods.size()?&h->methods[i]:nullptr;
}
static Il2CppSequencePoint* hybrid_next(const MethodInfo* m,void** iter) {
    auto data=hybrid_method(m);size_t i=(size_t)*iter;
    if(!data || i>=data->points.size()){*iter=nullptr;return nullptr;}
    *iter=(void*)(i+1);return &data->points[i];
}
extern "C" void hybrid_publish(const void* raw) {
    auto a=(const Il2CppAssembly*)raw;
    if(!hybridclr::metadata::MetadataUtil::IsInterpreterImage(a->image) || hybrid_find(a->image)) return;
    auto src=hybridclr::metadata::InterpreterImage::GetImage(a->image);
    if(!src || !src->GetPDBImage()) return;
    auto h=new HybridSymbols(src,src->GetPDBImage());
    h->next=hybrid_head.load();
    while(!hybrid_head.compare_exchange_weak(h->next,h)) {}
    fprintf(stderr,"HybridSymbols %s points=%zu\n",a->image->name,h->byId.size());
    if(il2cpp::utils::Debugger::GetIsDebuggerAttached()) {
        hybrid_emit_symbols(a,nullptr);
        for(unsigned i=1;i<h->files.size();++i)
            if(!h->files[i].empty()) hybrid_emit_symbols(a,src->GetTypeInfoFromTypeDefinitionRawIndex(i-1,false));
    }
}
// Instantiations share document/IL points but not stack layouts or IR offsets.
// Entries have the lifetime of the loaded image, just like sequence points.
static std::mutex layoutMutex;
static HybridSymbols::Instance* hybrid_instance(const MethodInfo* method, bool create)
{
    auto m = hybrid_method(method);
    if (!m || !method->is_inflated) return m;
    static std::unordered_map<const MethodInfo*, HybridSymbols::Instance> instances;
    std::lock_guard<std::mutex> guard(layoutMutex);
    if (create) return &instances[method];
    auto it = instances.find(method);
    return it == instances.end() ? nullptr : &it->second;
}

// Each promoted body owns a distinct IR map. Never overwrite an active frame's map.
using HybridIR = std::vector<std::pair<unsigned,Il2CppSequencePoint*> >;
static std::unordered_map<const void*,HybridIR> hybridBodies;
extern "C" void hybrid_bind_ir(const void* raw,const void* body,const void* records,unsigned count) {
    auto data = hybrid_method(static_cast<const MethodInfo*>(raw));
    if (!data || !count) return;
    auto map = static_cast<const hybridclr::metadata::ILMapper*>(records);
    HybridIR ir;
    for (unsigned i=0;i<count;++i) {
        auto p=std::lower_bound(data->points.begin(),data->points.end(),map[i].ilOffset,
            [](const Il2CppSequencePoint& a,unsigned b){return (unsigned)a.ilOffset<b;});
        if(p!=data->points.end() && (unsigned)p->ilOffset==map[i].ilOffset &&
           (ir.empty() || ir.back().second!=&*p))
            ir.emplace_back(map[i].irOffset,&*p);
    }
    if (ir.empty()) return;
    std::lock_guard<std::mutex> guard(layoutMutex);
    hybridBodies.emplace(body, std::move(ir));
}

static const HybridIR* hybrid_ir(const void* body) {
    std::lock_guard<std::mutex> guard(layoutMutex);
    auto it = hybridBodies.find(body);
    return it == hybridBodies.end() ? nullptr : &it->second;
}
// Publish a completed layout before executing the method. The debugger can
// request metadata concurrently, including before the first transformation.
static HybridSymbols::Layout* hybrid_layout(const MethodInfo* method)
{
    auto m = hybrid_instance(method, false);
    if (!m) return nullptr;
    std::lock_guard<std::mutex> guard(layoutMutex);
    return m->layout;
}

extern "C" void hybrid_locals(const MethodInfo* method, const void* raw,
                              unsigned count, unsigned codeSize, unsigned limit)
{
    using namespace hybridclr::metadata;
    auto m = hybrid_method(method);
    if (!m || hybrid_layout(method)) return;
    const bool captures = il2cpp::vm::Method::IsInstance(method) &&
        (std::strstr(method->klass->name, "DisplayClass") ||
         (std::strstr(method->klass->name, ">d__") && !std::strcmp(method->name, "MoveNext")));
    if (!captures && (!m->firstScope || !count)) return;
    auto slots = static_cast<hybridclr::interp::EvalStackVariable* const*>(raw);
    auto pdb = hybrid_find(method->klass->image)->symbols;
    const unsigned end = pdb->GetMetaReader().GetTableRowNum(TableType::LOCALVARIABLE) + 1;
    const unsigned scopes = pdb->GetMetaReader().GetTableRowNum(TableType::LOCALSCOPE);
    auto data = new HybridSymbols::Layout();
    for (unsigned i = m->firstScope; i && i <= m->lastScope; ++i) {
        auto scope = pdb->GetMetaReader().ReadLocalScope(i);
        unsigned stop = i < scopes ? pdb->GetMetaReader().ReadLocalScope(i + 1).variables : end;
        if (!scope.length || !scope.variables || stop > end || scope.startOffset >= codeSize ||
            scope.length > codeSize - scope.startOffset) continue;
        int block = (int)data->scopes.size();
        data->scopes.push_back({(int)scope.startOffset, (int)(scope.startOffset + scope.length)});
        for (unsigned j = scope.variables; j < stop; ++j) {
            auto v = pdb->GetMetaReader().ReadLocalVariable(j);
            if ((v.attributes & 1) || !v.name || v.index >= count) continue;
            const auto& slot = *slots[v.index];
            if (!slot.type || (unsigned)slot.evalStackOffset >= limit) continue;
            switch (slot.type->type) {
                case IL2CPP_TYPE_PTR: case IL2CPP_TYPE_FNPTR: case IL2CPP_TYPE_TYPEDBYREF:
                case IL2CPP_TYPE_VAR: case IL2CPP_TYPE_MVAR: case IL2CPP_TYPE_VOID: continue;
                default: break;
            }
            unsigned width = slot.evalStackObjectSize;
            if (!width || width > limit - (unsigned)slot.evalStackOffset) continue;
            // Keep the inflated signature: definition indices lose array rank,
            // byref flags and the concrete arguments of generic containers.
            data->entries.push_back({-1, (int)data->names.size(), block});
            data->types.push_back(slot.type);
            data->names.push_back(pdb->GetMetaReader().GetStringFromRawIndex(v.name));
            data->slots.push_back(slot.evalStackOffset);
        }
    }
    // Display backing storage separately. It may outlive the source variable;
    // never claim that a hoisted field proves lexical liveness after await.
    if (captures && codeSize) {
        const int block = (int)data->scopes.size();
        data->scopes.push_back({0, (int)codeSize});
        auto klass = method->klass;
        void* iter = nullptr;
        while (auto field = il2cpp::vm::Class::GetFields(klass, &iter)) {
            auto type = field->type;
            if ((type->attrs & FIELD_ATTRIBUTE_STATIC) || type->byref ||
                type->type == IL2CPP_TYPE_PTR || type->type == IL2CPP_TYPE_FNPTR ||
                type->type == IL2CPP_TYPE_TYPEDBYREF || type->type == IL2CPP_TYPE_VAR ||
                type->type == IL2CPP_TYPE_MVAR || field->offset < (int)sizeof(Il2CppObject)) continue;
            std::string name(field->name);
            if (name.empty()) continue;
            if (name[0] == '<') {
                auto split = name.find(">5__");
                if (split == std::string::npos || split <= 1) continue;
                name = name.substr(1, split - 1) + "#" + name.substr(split + 4);
            }
            unsigned offset = (unsigned)field->offset;
            if (offset >= klass->instance_size) continue;
            if (klass->byval_arg.valuetype) offset -= sizeof(Il2CppObject);
            data->captures.emplace_back("$captured." + name);
            data->entries.push_back({-1, (int)data->names.size(), block});
            data->names.push_back(data->captures.back().c_str());
            data->types.push_back(type);
            data->fieldOffsets.push_back(offset);
        }
    }
    data->header = {(int)codeSize, 0, (int)data->scopes.size()};
    auto instance = hybrid_instance(method, true);
    std::lock_guard<std::mutex> guard(layoutMutex);
    if (!instance->layout) instance->layout = data;
    else delete data;
}

const Il2CppType* hybrid_local_type(const MethodInfo* method, unsigned index)
{
    auto layout = hybrid_layout(method);
    return layout && index < layout->types.size() ? layout->types[index] : nullptr;
}

extern "C" int hybrid_visible(const void* raw, unsigned index, int offset)
{
    auto method = static_cast<const MethodInfo*>(raw);
    if (!hybrid_method(method)) return 1;
    auto layout = hybrid_layout(method);
    if (!layout || index >= layout->entries.size()) return 0;
    auto& scope = layout->scopes[layout->entries[index].scopeIndex];
    return offset >= scope.startOffset && offset < scope.endOffset;
}

// Stable addresses: the native unwind stack retains pointers across nested calls.
struct HybridFrame {
    HybridFrame* parent;
    const void* identity;
    const HybridIR* symbols;
    std::vector<void*> args, locals;
    void* thisSlot = nullptr;
    Il2CppSequencePointExecutionContext context;

    HybridFrame(HybridFrame* previous, const void* frame, const HybridIR* data,
                const MethodInfo* method, hybridclr::interp::StackObject* base,
                const hybridclr::interp::InterpMethodInfo* imi)
        : parent(previous), identity(frame), symbols(data),
          context(method, nullptr, nullptr, nullptr)
    {
        bool instance = il2cpp::vm::Method::IsInstance(method);
        // FrameGetThis dereferences once before the value serializer reads the slot.
        if (instance) {
            thisSlot = base;
            context.thisArg = &thisSlot;
        }
        args.reserve(imi->argCount);
        unsigned slot = 0;
        for (unsigned i = 0; i < imi->argCount; ++i) {
            if (i || !instance) args.push_back(base + slot);
            slot += imi->GetArgs()[i].stackObjectSize;
        }
        context.params = args.data();
        if (auto layout = hybrid_layout(method)) {
            for (auto slot : layout->slots) locals.push_back(base + slot);
            if (!layout->fieldOffsets.empty()) {
                auto self = *reinterpret_cast<unsigned char**>(base);
                for (auto offset : layout->fieldOffsets)
                    locals.push_back(self ? self + offset : nullptr);
            }
            context.locals = locals.data();
        }
    }
};

extern "C" void hybrid_leave(HybridFrame*& top, const void* frame)
{
    if (!top || (frame && top->identity != frame)) return;
    auto old = top;
    top = old->parent;
    delete old;
}

extern "C" void hybrid_visit(HybridFrame*& top, const void* frame, const MethodInfo* method,
                             unsigned offset, void* stack, const void* info)
{
    if (!top || top->identity != frame) {
        auto data = hybrid_ir(info);
        if (!data) return;
        top = new HybridFrame(top, frame, data, method,
            static_cast<hybridclr::interp::StackObject*>(stack),
            static_cast<const hybridclr::interp::InterpMethodInfo*>(info));
    }
    const auto& ir = *top->symbols;
    auto it = std::lower_bound(ir.begin(), ir.end(), offset,
        [](const std::pair<unsigned, Il2CppSequencePoint*>& a, unsigned b) { return a.first < b; });
    if (it == ir.end() || it->first != offset) return;
    top->context.currentSequencePoint = it->second;
    il2cpp::utils::Debugger::CheckSequencePoint(&top->context, it->second);
}

extern "C" int hybrid_is_interpreted_point(const void* value)
{
    auto point = static_cast<const Il2CppSequencePoint*>(value);
    for (auto h = hybrid_head.load(); h; h = h->next)
        if ((size_t)point->id < h->byId.size() && h->byId[point->id] == point) return 1;
    return 0;
}
