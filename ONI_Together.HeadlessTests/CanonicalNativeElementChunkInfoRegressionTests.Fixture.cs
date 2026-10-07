namespace ONI_Together.HeadlessTests;

internal static partial class CanonicalNativeElementChunkInfoRegressionTests
{
    private const string Fixture = """
        using System;
        using System.Collections.Generic;
        using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
        public static class ThermalPatchProbe {
            const long Image=0x10000000, Stub=0x10080000;
            const long Site=Image+CanonicalNativeElementChunkInfoCode.CallOffset;
            static void Check(bool value){if(!value)throw new Exception("thermal patch fixture failed");}
            static void Refuses(Action action){try{action();}catch(Exception){return;}throw new Exception("failure accepted");}
            sealed class Memory:ICanonicalNativeCodeMemory {
                public Dictionary<long,byte> Bytes=new();public List<string> Events=new();
                public string Fault;public bool UnsafeRollback,FaultUsed,Freed,Executable=true;
                public Memory(){Put(Image+CanonicalNativeElementChunkInfoCode.ContextOffset,CanonicalNativeElementChunkInfoCode.GrowthContext);
                    Put(Image+CanonicalNativeElementChunkInfoCode.AppendOffset,CanonicalNativeElementChunkInfoCode.AppendEntry);
                    Put(Image+0x149de,CanonicalNativeElementChunkInfoCode.Accumulation);
                    Put(Site,CanonicalNativeElementChunkInfoCode.OriginalCall);}
                void Trip(string name){Events.Add(name);if(Fault==name&&!FaultUsed){FaultUsed=true;throw new Exception(name);}}
                public void Put(long address,byte[] bytes){for(int i=0;i<bytes.Length;i++)Bytes[address+i]=bytes[i];}
                public byte[] Read(long address,int count){
                    if(address==Site && Bytes[Site+1]!=0x84)Trip("read-written-call");
                    var result=new byte[count];for(int i=0;i<count;i++)result[i]=Bytes[address+i];return result;}
                public long AllocateNear(long call){Check(call==Site);Trip("allocate");return Stub;}
                public void Write(long address,byte[] bytes){
                    if(address==Site){Check(!Executable);
                        if(bytes[1]!=0x84){Put(address,new[]{bytes[0],bytes[1]});Trip("write-call");}
                        else if(UnsafeRollback)throw new Exception("rollback blocked");
                        else Trip("rollback-write");
                    }else Trip("write-wrapper");Put(address,bytes);}
                public void Protect(long address,int count,bool executable,bool copy){
                    Check(!(executable&&copy));
                    if(address==Site){Trip(executable?"site-rx":"site-rw");Executable=executable;}
                    else {Check(address==Stub&&executable&&!copy);Trip("wrapper-rx");}}
                public void FlushInstructions(long address,int count){Trip(address==Site?"flush-call":"flush-wrapper");}
                public void Deallocate(long address){Check(address==Stub);Trip("free");Freed=true;}
            }
            public static byte[] Run(){
                var memory=new Memory();var patch=new CanonicalNativeElementChunkInfoPatch();
                patch.Install(Image,memory);Check(!memory.Freed&&memory.Executable);
                int count=memory.Events.Count;patch.Install(Image,memory);Check(memory.Events.Count==count+1);
                Refuses(()=>patch.Install(Image+0x100000,memory));
                memory.Bytes[Stub]^=1;Refuses(()=>patch.Install(Image,memory));
                foreach(string fault in new[]{"allocate","write-wrapper","wrapper-rx","site-rw","write-call","read-written-call","site-rx","flush-call"}){
                    memory=new Memory{Fault=fault};patch=new CanonicalNativeElementChunkInfoPatch();
                    Refuses(()=>patch.Install(Image,memory));Check(memory.Executable);
                    CanonicalNativeElementChunkInfoCode.RequireBytes(memory.Read(Site,5),CanonicalNativeElementChunkInfoCode.OriginalCall,"rollback");
                    Check(fault=="allocate"||memory.Freed);
                    patch.Install(Image,memory); // fully restored failures can retry
                }
                memory=new Memory{Fault="write-call",UnsafeRollback=true};patch=new CanonicalNativeElementChunkInfoPatch();
                Refuses(()=>patch.Install(Image,memory));Check(!memory.Freed&&memory.Executable);
                memory.UnsafeRollback=false;Refuses(()=>patch.Install(Image,memory));Check(!memory.Freed);
                foreach(long address in new[]{Image+CanonicalNativeElementChunkInfoCode.ContextOffset,
                    Image+CanonicalNativeElementChunkInfoCode.AppendOffset,Image+0x149de,Site}){
                    memory=new Memory();memory.Bytes[address]^=1;patch=new CanonicalNativeElementChunkInfoPatch();
                    Refuses(()=>patch.Install(Image,memory));Check(memory.Events.Count==0);
                }
                Check(BitConverter.ToInt32(CanonicalNativeElementChunkInfoCode.Call(4096,8192),1)==8192-4101);
                Check(BitConverter.ToInt32(CanonicalNativeElementChunkInfoCode.Call(8192,4096),1)==4096-8197);
                Refuses(()=>CanonicalNativeElementChunkInfoCode.Call(1,(long)int.MaxValue+7));
                Refuses(()=>CanonicalNativeElementChunkInfoCode.Call(1,(long)int.MinValue-1));
        #if OS_MAC
                NativeInstallProbe.Run();
        #endif
                return CanonicalNativeElementChunkInfoCode.Wrapper(0x1111111111111111);
            }
        }
        """;

    private const string NativeFixture = """
        #include <stdint.h>
        #include <stdio.h>
        #include <stdlib.h>
        #include <string.h>
        #include <dlfcn.h>
        #include <sys/mman.h>
        #include <libkern/OSCacheControl.h>
        typedef struct {uint32_t temperature,delta;} Row;
        typedef struct {Row *begin,*end,*capacity;} Vector;
        typedef void (*Append)(Vector *,size_t);
        static Append original;
        static uint32_t observed[64];
        static size_t calls;
        #define CHECK(x) do{if(!(x)){fprintf(stderr,"check failed line %d: %s\n",__LINE__,#x);exit(1);}}while(0)
        static uint64_t recording_append(Vector *v,size_t amount){
            original(v,amount);calls++;
            for(size_t i=0;i<(size_t)(v->end-v->begin);i++)observed[i]=v->begin[i].temperature;
            return UINT64_C(0x12345678aabbccdd);
        }
        static uint32_t contribution(uint32_t bits){
            float value,heat=0.003f;memcpy(&value,&bits,4);
            __asm__ volatile("addss %1,%0":"+x"(value):"x"(heat));
            memcpy(&bits,&value,4);return bits;
        }
        static void scenario(uint64_t (*patched)(Vector*,size_t),size_t capacity,size_t added){
            struct{uint64_t before;Vector vector;uint64_t after;} guard;
            guard.before=UINT64_C(0x6789abcdef012345);guard.after=~guard.before;
            Vector *v=&guard.vector;v->begin=malloc(capacity*8);CHECK(v->begin);
            v->end=v->begin+5;v->capacity=v->begin+capacity;
            uint32_t deltas[]={0x40200000,0x7f800000,0xff800000,0x7fc01234,0x80000000};
            for(size_t i=0;i<capacity;i++)v->begin[i]=(Row){0x40112233+(uint32_t)i,0xffffffff};
            for(size_t i=0;i<5;i++)v->begin[i].delta=deltas[i];
            Row preserved[5];memcpy(preserved,v->begin,sizeof preserved);
            Row tail={0,0};if(capacity>5+added)tail=v->begin[5+added];
            size_t previous=calls;
            CHECK(patched(v,added)==UINT64_C(0x12345678aabbccdd));CHECK(calls==previous+1);
            CHECK((size_t)(v->end-v->begin)==5+added);
            CHECK(memcmp(v->begin,preserved,sizeof preserved)==0);
            for(size_t i=0;i<5+added;i++)CHECK(v->begin[i].temperature==observed[i]);
            for(size_t i=5;i<5+added;i++){CHECK(v->begin[i].delta==0);CHECK(contribution(v->begin[i].delta)==contribution(0));}
            if(capacity>5+added)CHECK(memcmp(&v->begin[5+added],&tail,sizeof tail)==0);
            CHECK(guard.before==UINT64_C(0x6789abcdef012345)&&guard.after==~guard.before);
            free(v->begin);
        }
        int main(int argc,char **argv){
            CHECK(argc==3);void *library=dlopen(argv[2],RTLD_NOW|RTLD_LOCAL);CHECK(library);
            Dl_info info;CHECK(dladdr(dlsym(library,"SYSINFO_Acquire"),&info)!=0);
            original=(Append)((uint8_t*)info.dli_fbase+0x15780);
            // Actual audited libc++ append exposes poisoned NEW row unchanged.
            Vector bad;bad.begin=malloc(10*8);CHECK(bad.begin);bad.end=bad.begin+5;bad.capacity=bad.begin+10;
            for(size_t i=0;i<10;i++)bad.begin[i]=(Row){0x40112233,0xffffffff};
            original(&bad,3);CHECK(bad.begin[5].delta==0xffffffff);CHECK(contribution(bad.begin[5].delta)==0xffffffff);free(bad.begin);
            FILE *file=fopen(argv[1],"rb");CHECK(file);uint8_t code[256];size_t size=fread(code,1,sizeof code,file);fclose(file);
            CHECK(size>40&&size<sizeof code&&code[25]==0x49&&code[26]==0xbe);
            uint64_t callback=(uint64_t)(uintptr_t)recording_append;memcpy(code+27,&callback,8);
            void *page=mmap(NULL,4096,PROT_READ|PROT_WRITE,MAP_PRIVATE|MAP_ANON,-1,0);CHECK(page!=MAP_FAILED);
            memcpy(page,code,size);sys_icache_invalidate(page,size);CHECK(mprotect(page,4096,PROT_READ|PROT_EXEC)==0);
            scenario(page,16,3);scenario(page,5,9);scenario(page,16,0);
            CHECK(munmap(page,4096)==0);dlclose(library);puts("x86_64 audited append + production wrapper passed");return 0;
        }
        """;
}
