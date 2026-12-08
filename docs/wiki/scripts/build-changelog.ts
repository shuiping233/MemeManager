import * as fs from 'node:fs';
import * as path from 'node:path';
import { fileURLToPath } from 'node:url';

const REPO_ROOT = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../../..');
const SOURCE_DIR = path.join(REPO_ROOT, 'docs/wiki/changelog/zh');
const OUTPUT_FILE = path.join(REPO_ROOT, 'docs/wiki/docs/zh/changelog.md');

type ChangelogEntry = {
  tag: string;
  date: string;
  url: string;
  prerelease: boolean;
  body: string;
};

function parseFrontmatter(text: string): { meta: Record<string, string>; body: string } {
  const normalized = text.replace(/\r\n/g, '\n');
  if (!normalized.startsWith('---\n')) return { meta: {}, body: normalized };
  const end = normalized.indexOf('\n---\n', 4);
  if (end === -1) return { meta: {}, body: normalized };

  const meta: Record<string, string> = {};
  for (const line of normalized.slice(4, end).split('\n')) {
    const separator = line.indexOf(':');
    if (separator === -1) continue;
    const key = line.slice(0, separator).trim();
    let value = line.slice(separator + 1).trim();
    if ((value.startsWith('"') && value.endsWith('"')) || (value.startsWith("'") && value.endsWith("'"))) {
      value = value.slice(1, -1);
    }
    meta[key] = value;
  }

  return {
    meta,
    body: normalized.slice(end + 5).replace(/^\n+/, ''),
  };
}

// 分类标题只作为正文粗体，避免进入右侧目录；右侧目录只保留版本号 H2。
function formatBodyHeadings(body: string): string {
  let inFence = false;
  const lines = body.split('\n').map(line => {
    const trimmed = line.trimStart();
    if (trimmed.startsWith('```') || trimmed.startsWith('~~~')) {
      inFence = !inFence;
      return line;
    }
    if (inFence) return line;

    const match = /^(#{1,6})\s+(.*)$/.exec(line);
    if (!match) return line;
    const text = match[2].replace(/\s+#+\s*$/, '').trim();
    return text ? `**${text}**` : line;
  });
  return lines.join('\n').trim();
}

function readEntries(): ChangelogEntry[] {
  if (!fs.existsSync(SOURCE_DIR)) return [];

  const entries: ChangelogEntry[] = [];
  for (const name of fs.readdirSync(SOURCE_DIR)) {
    if (!/^v.*\.md$/i.test(name)) continue;
    const text = fs.readFileSync(path.join(SOURCE_DIR, name), 'utf8');
    const { meta, body } = parseFrontmatter(text);
    const tag = meta.tag || path.basename(name, '.md');
    entries.push({
      tag,
      date: meta.date || '',
      url: meta.url || `https://github.com/shuiping233/MemeManager/releases/tag/${tag}`,
      prerelease: meta.prerelease === 'true',
      body,
    });
  }

  return entries.sort((a, b) => {
    if (a.date !== b.date) return b.date.localeCompare(a.date);
    return b.tag.localeCompare(a.tag, undefined, { numeric: true });
  });
}

function render(entries: ChangelogEntry[]): string {
  const sections = entries.map(entry => {
    const label = entry.date
      ? `[${entry.tag}](${entry.url}) · ${entry.date}`
      : `[${entry.tag}](${entry.url})`;
    const suffix = entry.prerelease ? '（预发布）' : '';
    const body = formatBodyHeadings(entry.body);
    return `## ${label}${suffix}${body ? `\n\n${body}` : ''}`;
  });

  const content = sections.length ? sections.join('\n\n---\n\n') : '暂无更新记录。';
  return `# 更新记录

> 本页由 GitHub Releases 自动生成
>
> 更完整的阶段性版本演进分析见 [版本演进总结](/dev/version-history)

${content}
`;
}

export function buildChangelog(): void {
  const entries = readEntries();
  fs.mkdirSync(path.dirname(OUTPUT_FILE), { recursive: true });
  fs.writeFileSync(OUTPUT_FILE, render(entries), 'utf8');
  console.log(`[changelog] generated ${entries.length} versions -> ${path.relative(REPO_ROOT, OUTPUT_FILE)}`);
}
