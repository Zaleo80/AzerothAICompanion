// Offline only. Build with the pinned Recast sources, never loaded by the application.
#include <Recast.h>
#include <cstdint>
#include <cmath>
#include <vector>

namespace {
constexpr float step = .5f;
constexpr float vertical = .125f;
constexpr int clearance = 20;
constexpr int climb = 6;
struct Field {
    rcContext context;
    rcHeightfield grid;
};
struct Cell {
    uint16_t x, y, height, links;
};
}

extern "C" __declspec(dllexport) Field* create(int x, int y, int width, int height) {
    auto field = new Field;
    float low[] = { x*step,-384,y*step };
    float high[] = { (x+width)*step,640,(y+height)*step };
    if (!rcCreateHeightfield(&field->context,field->grid,width,height,low,high,step,vertical)) {
        delete field;
        return nullptr;
    }
    return field;
}

extern "C" __declspec(dllexport) bool add(Field* field, const float* faces, int count, int kind) {
    for (int i=0;i<count;++i,faces+=9) {
        float a[3], b[3];
        for (int j=0;j<3;++j) {
            a[j]=faces[j+3]-faces[j];
            b[j]=faces[j+6]-faces[j];
        }
        float nx=a[1]*b[2]-a[2]*b[1], ny=a[2]*b[0]-a[0]*b[2], nz=a[0]*b[1]-a[1]*b[0];
        // Only upward surfaces below 40 degrees can support a walk.
        bool valid=ny>0 && ny*ny>.587f*(nx*nx+ny*ny+nz*nz);
        if (!rcRasterizeTriangle(&field->context,faces,faces+3,faces+6,valid?kind:0,field->grid,1)) return false;
    }
    return true;
}

extern "C" __declspec(dllexport) int finish(Field* field, Cell* out, int limit) {
    auto& grid=field->grid;
    auto ctx=&field->context;
    rcFilterLowHangingWalkableObstacles(ctx,climb,grid);
    rcFilterLedgeSpans(ctx,clearance,climb,grid);
    rcFilterWalkableLowHeightSpans(ctx,clearance,grid);
    rcCompactHeightfield compact;
    if (!rcBuildCompactHeightfield(ctx,clearance,climb,grid,compact)
        || !rcErodeWalkableArea(ctx,1,compact)) return -1;
    int count=0;
    for (int y=0;y<grid.height;++y) for (int x=0;x<grid.width;++x) {
        auto col=compact.cells[y*grid.width+x];
        for (unsigned i=col.index;i<col.index+col.count;++i) {
            if (!compact.areas[i]) continue;
            auto& span=compact.spans[i];
            unsigned mask=0;
            for (int dir=0;dir<4;++dir) {
                int offset=rcGetCon(span,dir);
                if (offset==RC_NOT_CONNECTED) continue;
                int next=(y+rcGetDirOffsetY(dir))*grid.width+x+rcGetDirOffsetX(dir);
                unsigned other=compact.cells[next].index+offset;
                if (compact.areas[other] && rcGetCon(compact.spans[other],(dir+2)%4)==int(i-col.index))
                    mask|=1u<<dir;
            }
            if (!mask) continue;
            // Keep sky clearance independent of ground connectivity.
            if (compact.areas[i]==1) {
                auto p=grid.spans[y*grid.width+x];
                while (p && p->smax<span.y) p=p->next;
                if (p && !p->next && p->smax==span.y) mask|=16;
            }
            if (count>=limit) return -1;
            out[count++]={uint16_t(x),uint16_t(y),span.y,uint16_t(mask)};
        }
    }
    return count;
}

extern "C" __declspec(dllexport) void release(Field* field) { delete field; }
