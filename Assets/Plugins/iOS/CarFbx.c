// Runtime FBX import via ufbx (MIT, ufbx.c/h beside this file): flatten the
// scene to triangles in Unity space (left-handed, Y up, metres, X mirrored,
// winding flipped) for ImportedCar.cs. One cached scene at a time.
#include "ufbx.h"
#include <string.h>
#include <stdlib.h>
#include <math.h>

static ufbx_scene *g_scene;
static int g_tris, g_mats;

void PR_FbxFree(void) {
    if (g_scene) ufbx_free_scene(g_scene);
    g_scene = NULL; g_tris = g_mats = 0;
}

// returns 1 on success; tri/mat counts through the pointers
int PR_FbxLoad(const char *path, int *triCount, int *matCount) {
    PR_FbxFree();
    ufbx_load_opts opts = {0};
    opts.target_axes = ufbx_axes_right_handed_y_up;
    opts.target_unit_meters = 1.0f;
    opts.generate_missing_normals = true;
    opts.load_external_files = false;
    ufbx_error err;
    g_scene = ufbx_load_file(path, &opts, &err);
    if (!g_scene) return 0;
    g_mats = (int)g_scene->materials.count;
    g_tris = 0;
    for (size_t i = 0; i < g_scene->nodes.count; i++) {
        ufbx_node *node = g_scene->nodes.data[i];
        if (node->mesh) g_tris += (int)node->mesh->num_triangles;
    }
    if (triCount) *triCount = g_tris;
    if (matCount) *matCount = g_mats;
    return g_tris > 0 ? 1 : 0;
}

// pos/nrm: 9 floats per triangle, uv: 6, mat: 1 int (scene material index or -1)
int PR_FbxCopy(float *pos, float *nrm, float *uv, int *mat) {
    if (!g_scene) return 0;
    int t = 0;
    uint32_t *idx = NULL; size_t idxCap = 0;
    for (size_t ni = 0; ni < g_scene->nodes.count; ni++) {
        ufbx_node *node = g_scene->nodes.data[ni];
        ufbx_mesh *mesh = node->mesh;
        if (!mesh) continue;
        if (mesh->max_face_triangles * 3 > idxCap) {
            idxCap = mesh->max_face_triangles * 3;
            idx = realloc(idx, idxCap * sizeof(uint32_t));
        }
        // normal matrix: geometry_to_world without translation, renormalised per vertex
        for (size_t fi = 0; fi < mesh->faces.count; fi++) {
            ufbx_face face = mesh->faces.data[fi];
            uint32_t n = ufbx_triangulate_face(idx, idxCap, mesh, face);
            int mi = -1;
            if (mesh->face_material.count == mesh->faces.count) {
                uint32_t fm = mesh->face_material.data[fi];
                ufbx_material *m = NULL;
                if (fm < node->materials.count) m = node->materials.data[fm];
                else if (fm < mesh->materials.count) m = mesh->materials.data[fm];
                if (m) mi = (int)m->typed_id;
            }
            for (uint32_t k = 0; k < n; k++, t++) {
                // flip winding for the X mirror: emit corners 0,2,1 of each triangle
                static const int order[3] = {0, 2, 1};
                for (int c = 0; c < 3; c++) {
                    uint32_t ix = idx[k * 3 + order[c]];
                    ufbx_vec3 p = ufbx_transform_position(&node->geometry_to_world,
                                                         ufbx_get_vertex_vec3(&mesh->vertex_position, ix));
                    ufbx_vec3 nn = mesh->vertex_normal.exists
                        ? ufbx_transform_direction(&node->geometry_to_world,
                                                   ufbx_get_vertex_vec3(&mesh->vertex_normal, ix))
                        : (ufbx_vec3){0, 1, 0};
                    double nl = sqrt(nn.x * nn.x + nn.y * nn.y + nn.z * nn.z);
                    if (nl > 1e-9) { nn.x /= nl; nn.y /= nl; nn.z /= nl; }
                    float *pp = pos + (t * 3 + c) * 3, *pn = nrm + (t * 3 + c) * 3, *pu = uv + (t * 3 + c) * 2;
                    pp[0] = -(float)p.x; pp[1] = (float)p.y; pp[2] = (float)p.z;
                    pn[0] = -(float)nn.x; pn[1] = (float)nn.y; pn[2] = (float)nn.z;
                    if (mesh->vertex_uv.exists) {
                        ufbx_vec2 u = ufbx_get_vertex_vec2(&mesh->vertex_uv, ix);
                        pu[0] = (float)u.x; pu[1] = (float)u.y;
                    } else { pu[0] = pu[1] = 0; }
                }
                mat[t] = mi;
            }
        }
    }
    free(idx);
    return t;
}

// material i: rgba diffuse, name, embedded texture blob (pointer into the
// scene, valid until PR_FbxFree) and its file name for external lookup
int PR_FbxMaterial(int i, float *rgba, char *name, int nameLen,
                   const void **texData, int *texLen, char *texName, int texNameLen) {
    if (!g_scene || i < 0 || i >= g_mats) return 0;
    ufbx_material *m = g_scene->materials.data[i];
    ufbx_vec4 c = m->pbr.base_color.value_vec4;
    if (c.x == 0 && c.y == 0 && c.z == 0) c = m->fbx.diffuse_color.value_vec4;
    rgba[0] = (float)c.x; rgba[1] = (float)c.y; rgba[2] = (float)c.z;
    rgba[3] = c.w > 0 ? (float)c.w : 1.0f;
    if (name && nameLen > 0) {
        size_t n = m->name.length < (size_t)(nameLen - 1) ? m->name.length : (size_t)(nameLen - 1);
        memcpy(name, m->name.data, n); name[n] = 0;
    }
    ufbx_texture *tex = m->pbr.base_color.texture;
    if (!tex) tex = m->fbx.diffuse_color.texture;
    if (texData) *texData = tex ? tex->content.data : NULL;
    if (texLen) *texLen = tex ? (int)tex->content.size : 0;
    if (texName && texNameLen > 0) {
        texName[0] = 0;
        if (tex) {
            const char *fn = tex->filename.data;
            size_t fl = tex->filename.length;
            if (!fn || fl == 0) { fn = tex->relative_filename.data; fl = tex->relative_filename.length; }
            if (fn && fl) {
                size_t n = fl < (size_t)(texNameLen - 1) ? fl : (size_t)(texNameLen - 1);
                memcpy(texName, fn, n); texName[n] = 0;
            }
        }
    }
    return 1;
}
