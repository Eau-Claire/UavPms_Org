#!/usr/bin/env node
// Sinh docs/contracts/api-index.md từ docs/contracts/openapi.json (Node thuần, 0 dependency).
// Chạy: node scripts/sync/generate-api-index.mjs   (sau mỗi lần xuất lại openapi.json)
// Mục đích: AI/dev tra 1 bảng gọn trước khi thêm/sửa endpoint, tránh tạo route trùng (Contract-First).

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const REPO_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..');
const OPENAPI_FILE = path.join(REPO_ROOT, 'docs', 'contracts', 'openapi.json');
const OUTPUT_FILE = path.join(REPO_ROOT, 'docs', 'contracts', 'api-index.md');
const API_PREFIX = '/api/v1';
const HTTP_METHODS = ['get', 'post', 'put', 'patch', 'delete'];
const REQUIRED_ERROR_CODES = ['400', '401', '403', '404'];

// Cụm route chồng chéo đã biết. Script chỉ cảnh báo cụm nào thực sự còn >= 2 biến thể trong openapi.json.
const KNOWN_CLUSTERS = [
  {
    title: 'Kiểm định kỹ thuật UAV (BIST/FC/nhập tay)',
    canonical: 'ghi `POST /uavs/{droneId}/inspections`, đọc `GET /uavs/{droneId}/inspections[/latest]` (BE-REQ-101 Contract Lock)',
    patterns: [/^\/drones\/\{id\}\/technical-inspections$/, /^\/drones\/\{id\}\/basic-technical-check$/, /^\/drone-technical-inspections/, /^\/uavs\/\{droneId\}\/inspections/],
  },
  {
    title: 'AI detections / anomalies',
    canonical: 'đọc theo mission: `/missions/{missionId}/ai-analysis/detections`; duyệt từng lỗi: `/anomalies/{id}/*`',
    patterns: [/^\/missions\/\{id\}\/detections$/, /^\/missions\/\{missionId\}\/detections\//, /^\/missions\/\{missionId\}\/ai-analysis\/detections/, /^\/anomalies/],
  },
  {
    title: 'Upload media nhiệm vụ',
    canonical: '`POST /missions/{id}/media`',
    patterns: [/^\/missions\/\{id\}\/media$/, /^\/inspections\/upload$/, /^\/ai-analysis\/upload$/],
  },
  {
    title: 'Danh sách thông báo',
    canonical: '`GET /notifications`',
    patterns: [/^\/notifications$/, /^\/notifications\/history$/],
  },
  {
    title: 'Đóng hồ sơ Pre-Mission',
    canonical: '`POST /pre-mission-assessments/{id}/create-mission` (tự tiêu thụ hồ sơ)',
    patterns: [/^\/pre-mission-assessments\/\{id\}\/mark-completed$/, /^\/pre-mission-assessments\/\{id\}\/consume$/],
  },
];

function readOpenApi() {
  if (!fs.existsSync(OPENAPI_FILE)) {
    throw new Error(`Không tìm thấy ${path.relative(REPO_ROOT, OPENAPI_FILE)}`);
  }
  const raw = fs.readFileSync(OPENAPI_FILE, 'utf8').replace(/^﻿/, '');
  return JSON.parse(raw);
}

function shortPath(fullPath) {
  return fullPath.startsWith(API_PREFIX) ? fullPath.slice(API_PREFIX.length) || '/' : fullPath;
}

function schemaName(schema) {
  if (!schema) return '';
  if (schema.$ref) return schema.$ref.split('/').pop();
  if (schema.type === 'array') return `${schemaName(schema.items) || 'object'}[]`;
  return schema.type || '';
}

function requestSchema(op) {
  const content = op.requestBody?.content;
  if (!content) return '—';
  const multipart = content['multipart/form-data'];
  if (multipart) {
    const fields = Object.keys(multipart.schema?.properties || {});
    return `multipart(${fields.join(', ')})`;
  }
  const json = content['application/json'] || Object.values(content)[0];
  return schemaName(json?.schema) || '—';
}

function responseSchema(op) {
  const content = op.responses?.['200']?.content || op.responses?.['201']?.content;
  if (!content) return '—';
  const json = content['application/json'] || Object.values(content)[0];
  return schemaName(json?.schema) || '—';
}

function queryParams(op) {
  return (op.parameters || []).filter((p) => p.in === 'query').map((p) => p.name);
}

function collectOperations(doc) {
  const operations = [];
  for (const [fullPath, item] of Object.entries(doc.paths || {})) {
    for (const method of HTTP_METHODS) {
      const op = item[method];
      if (!op) continue;
      operations.push({
        method: method.toUpperCase(),
        path: shortPath(fullPath),
        tag: (op.tags || ['-'])[0],
        request: requestSchema(op),
        response: responseSchema(op),
        query: queryParams(op),
        codes: Object.keys(op.responses || {}),
        notes: [],
      });
    }
  }
  operations.sort((a, b) => a.tag.localeCompare(b.tag) || a.path.localeCompare(b.path) || a.method.localeCompare(b.method));
  return operations;
}

function key(op) {
  return `${op.method} ${op.path}`;
}

// Mỗi detector trả về danh sách cảnh báo { title, ops[], fix }.
function detectKnownClusters(operations) {
  const warnings = [];
  for (const cluster of KNOWN_CLUSTERS) {
    const members = operations.filter((op) => cluster.patterns.some((re) => re.test(op.path)));
    const distinctPaths = new Set(members.map((op) => op.path));
    if (distinctPaths.size < 2) continue;
    warnings.push({ title: `Cụm chồng chéo — ${cluster.title}`, ops: members, fix: `Chuẩn duy nhất: ${cluster.canonical}. Không thêm biến thể mới.` });
  }
  return warnings;
}

function detectMethodAliases(operations) {
  const warnings = [];
  const byPath = new Map();
  for (const op of operations) {
    if (op.method === 'GET' || op.method === 'DELETE' || op.request === '—') continue;
    const list = byPath.get(op.path) || [];
    list.push(op);
    byPath.set(op.path, list);
  }
  for (const [p, list] of byPath) {
    const sameBody = list.filter((op) => op.request === list[0].request);
    if (sameBody.length < 2) continue;
    warnings.push({ title: `Bí danh method — \`${p}\``, ops: sameBody, fix: 'Giữ 1 method chuẩn (PUT cho cập nhật, POST cho hành động); method còn lại là legacy.' });
  }
  return warnings;
}

function detectSameBodySiblings(operations) {
  const warnings = [];
  const groups = new Map();
  for (const op of operations) {
    if (op.request === '—' || op.request.startsWith('multipart')) continue;
    const groupKey = `${op.method}|${op.request}`;
    const list = groups.get(groupKey) || [];
    list.push(op);
    groups.set(groupKey, list);
  }
  for (const list of groups.values()) {
    const paths = new Set(list.map((op) => op.path));
    if (paths.size < 2) continue;
    warnings.push({ title: `Cùng request schema \`${list[0].request}\` trên nhiều route`, ops: list, fix: 'Kiểm tra có phải 2 tên cho 1 hành động; nếu đúng, giữ 1 route.' });
  }
  return warnings;
}

function detectMissingIdActions(operations) {
  const warnings = [];
  const paths = new Set(operations.map((op) => op.path));
  for (const op of operations) {
    const match = op.path.match(/^(.*\/([a-z-]+))\/([a-z-]+)$/);
    if (!match) continue;
    const [, collection, , action] = match;
    const siblingWithId = [...paths].find((p) => p.startsWith(`${collection}/{`) && p.endsWith(`}/${action}`));
    if (!siblingWithId) continue;
    warnings.push({ title: `Hành động thiếu \`{id}\` trên path — \`${op.path}\``, ops: [op, ...operations.filter((o) => o.path === siblingWithId)], fix: `Dùng \`${siblingWithId}\` (id phần tử nằm trên path, không trong body).` });
  }
  return warnings;
}

function detectSnakeCaseSchemas(doc, operations) {
  const warnings = [];
  for (const [name, schema] of Object.entries(doc.components?.schemas || {})) {
    const snakeProps = Object.keys(schema.properties || {}).filter((prop) => prop.includes('_'));
    if (snakeProps.length === 0) continue;
    const users = operations.filter((op) => op.request === name || op.response === name);
    warnings.push({ title: `Schema \`${name}\` dùng snake_case (${snakeProps.length} field: ${snakeProps.slice(0, 4).join(', ')}…)`, ops: users, fix: 'Vi phạm `C-05` camelCase. Không thêm field snake_case mới; đổi tên cần mục HANDOFF + FE cùng đợt.' });
  }
  return warnings;
}

function detectPaginationMix(operations) {
  const pageOps = operations.filter((op) => op.query.includes('page'));
  const pageIndexOps = operations.filter((op) => op.query.includes('pageIndex'));
  if (pageOps.length === 0 || pageIndexOps.length === 0) return [];
  return [{ title: `Phân trang lệch chuẩn: \`pageIndex\` (${pageIndexOps.length} route) vs \`page\` (${pageOps.length} route)`, ops: pageIndexOps, fix: 'Chuẩn `page`/`pageSize` 1-based (`C-05`). Route mới cấm dùng `pageIndex`.' }];
}

function detectPrefixDuplicateGets(operations) {
  const warnings = [];
  const gets = operations.filter((op) => op.method === 'GET' && op.query.length > 0);
  for (const base of gets) {
    for (const other of gets) {
      if (other === base || !other.path.startsWith(`${base.path}/`) || other.path.includes('{')) continue;
      const sameQuery = base.query.join(',') === other.query.join(',');
      if (sameQuery && base.tag === other.tag) {
        warnings.push({ title: `GET trùng tham số — \`${base.path}\` vs \`${other.path}\``, ops: [base, other], fix: `Giữ \`${base.path}\`.` });
      }
    }
  }
  return warnings;
}

// Bỏ cảnh báo mà toàn bộ route đã nằm trong 1 cảnh báo đứng trước (cảnh báo cụ thể hơn được đặt trước).
function dedupeWarnings(warnings) {
  const kept = [];
  for (const warning of warnings) {
    const routes = warning.ops.map(key);
    const covered = kept.some((k) => {
      const keptRoutes = new Set(k.ops.map(key));
      return routes.length > 0 && routes.every((r) => keptRoutes.has(r));
    });
    if (!covered) kept.push(warning);
  }
  return kept;
}

function escapeCell(text) {
  return String(text).replace(/\|/g, '\\|');
}

function renderIndex(doc, operations, warnings) {
  warnings.forEach((w, i) => {
    const code = `W-${String(i + 1).padStart(2, '0')}`;
    w.code = code;
    for (const op of w.ops) if (!op.notes.includes(code)) op.notes.push(code);
  });

  const missingResponse = operations.filter((op) => op.response === '—').length;
  const missingErrors = operations.filter((op) => REQUIRED_ERROR_CODES.some((c) => !op.codes.includes(c))).length;
  const pathCount = Object.keys(doc.paths || {}).length;

  const lines = [];
  lines.push('# API Index (generated — KHÔNG sửa tay)');
  lines.push('');
  lines.push(`> Sinh bởi \`node scripts/sync/generate-api-index.mjs\` từ \`docs/contracts/openapi.json\` (OpenAPI ${doc.openapi}, \`${doc.info?.title}\` ${doc.info?.version}). Path bỏ tiền tố \`${API_PREFIX}\`.`);
  lines.push(`> **${pathCount} path / ${operations.length} operation.** Thiếu response schema 200: **${missingResponse}/${operations.length}**; thiếu đủ \`${REQUIRED_ERROR_CODES.join('/')}\` trong \`[ProducesResponseType]\`: **${missingErrors}/${operations.length}**.`);
  lines.push('> Luật: tra bảng này **trước** khi thêm/sửa endpoint. Route trong mục Cảnh báo là legacy — cấm gọi thêm hoặc nhân bản.');
  lines.push('');
  lines.push('## Cảnh báo Route Trùng Lặp / Legacy (Cấm gọi thêm hoặc nhân bản)');
  lines.push('');
  lines.push('| Mã | Vấn đề | Route liên quan | Hướng xử lý |');
  lines.push('|---|---|---|---|');
  for (const w of warnings) {
    const routes = w.ops.map((op) => `\`${key(op)}\``).join('<br>') || '—';
    lines.push(`| ${w.code} | ${escapeCell(w.title)} | ${routes} | ${escapeCell(w.fix)} |`);
  }
  lines.push('');
  lines.push('## Bảng tra cứu');
  lines.push('');
  lines.push('| Method | Path | Tag | Request Schema | Response Schema | Notes |');
  lines.push('|---|---|---|---|---|---|');
  for (const op of operations) {
    const notes = [...op.notes];
    if (op.query.length > 0) notes.push(`q: ${op.query.join(',')}`);
    lines.push(`| ${op.method} | \`${escapeCell(op.path)}\` | ${op.tag} | ${escapeCell(op.request)} | ${escapeCell(op.response)} | ${escapeCell(notes.join('; '))} |`);
  }
  lines.push('');
  return lines.join('\n');
}

function main() {
  const doc = readOpenApi();
  const operations = collectOperations(doc);
  const warnings = dedupeWarnings([
    ...detectKnownClusters(operations),
    ...detectMissingIdActions(operations),
    ...detectMethodAliases(operations),
    ...detectSameBodySiblings(operations),
    ...detectSnakeCaseSchemas(doc, operations),
    ...detectPaginationMix(operations),
    ...detectPrefixDuplicateGets(operations),
  ]);
  fs.writeFileSync(OUTPUT_FILE, renderIndex(doc, operations, warnings), 'utf8');
  console.log(`api-index.md: ${operations.length} operations, ${warnings.length} warnings -> ${path.relative(REPO_ROOT, OUTPUT_FILE)}`);
}

try {
  main();
} catch (error) {
  console.error(`generate-api-index failed: ${error.message}`);
  process.exit(1);
}
