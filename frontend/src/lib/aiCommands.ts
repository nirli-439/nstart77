// AI Commands: preset + user-defined prompt templates that run on the clipboard or
// typed text and send the result to Gemini Desktop, ChatGPT (web) or Claude (web).
import { callBridge } from './bridge';

export type AiProvider = 'gemini' | 'chatgpt' | 'claude';

export const AI_PROVIDERS: { id: AiProvider; name: string; icon: string }[] = [
  { id: 'gemini', name: 'Gemini Desktop', icon: 'gemini' },
  { id: 'chatgpt', name: 'ChatGPT', icon: 'chatgpt' },
  { id: 'claude', name: 'Claude', icon: 'claude' },
];

export const AI_LANGUAGES = [
  'English', 'Hebrew', 'Spanish', 'French', 'German', 'Italian', 'Portuguese', 'Russian', 'Arabic',
  'Chinese (Simplified)', 'Japanese', 'Korean', 'Hindi', 'Turkish', 'Dutch', 'Polish', 'Ukrainian',
];

/** Settings keys used by AI commands (stored through settings.set) */
export const AI_SETTING_PROVIDER = 'aiDefaultProvider';
export const AI_SETTING_LANGUAGE = 'aiTargetLanguage';
export const AI_SETTING_CUSTOM = 'aiCustomCommands';

export interface AiCommandDef {
  id: string;
  name: string;
  description: string;
  /**
   * Prompt template. Placeholders:
   *   {clipboard} clipboard text, {query} typed text, {text} typed text or clipboard,
   *   {language} target translation language
   */
  template: string;
  /** Optional per-command provider override */
  provider?: AiProvider;
  custom?: boolean;
  keywords?: string[];
}

export const AI_PRESETS: AiCommandDef[] = [
  { id: 'summarize', name: 'Summarize', description: 'Concise summary of the text', template: 'Summarize the following text:\n\n{text}', keywords: ['tldr', 'summary'] },
  { id: 'explain', name: 'Explain', description: 'Explain it in simple terms', template: 'Explain the following in simple, clear terms:\n\n{text}', keywords: ['eli5', 'what'] },
  { id: 'fix-grammar', name: 'Fix Spelling & Grammar', description: 'Correct mistakes, keep the tone', template: 'Fix the spelling and grammar of the following text. Keep the original meaning, tone and language, and reply with only the corrected text:\n\n{text}', keywords: ['proofread', 'typo', 'correct'] },
  { id: 'rewrite-professional', name: 'Rewrite Professionally', description: 'Polished, professional tone', template: 'Rewrite the following text in a clear, professional tone. Reply with only the rewritten text:\n\n{text}', keywords: ['formal', 'business', 'tone'] },
  { id: 'rewrite-casual', name: 'Rewrite Casually', description: 'Friendly, relaxed tone', template: 'Rewrite the following text in a friendly, casual tone. Reply with only the rewritten text:\n\n{text}', keywords: ['friendly', 'informal', 'tone'] },
  { id: 'rewrite-shorter', name: 'Make Shorter', description: 'Same message, fewer words', template: 'Rewrite the following text to be much shorter while keeping the key information. Reply with only the rewritten text:\n\n{text}', keywords: ['shorten', 'concise', 'trim'] },
  { id: 'translate', name: 'Translate', description: 'Translate to your target language', template: 'Translate the following text to {language}. Reply with only the translation:\n\n{text}', keywords: ['language', 'translation'] },
  { id: 'explain-code', name: 'Explain Code', description: 'What the code does, step by step', template: 'Explain what the following code does, step by step, and point out any bugs or risks:\n\n```\n{text}\n```', keywords: ['code', 'programming', 'review'] },
  { id: 'write-reply', name: 'Write a Reply', description: 'Draft a reply to a message', template: 'Write a reply to the following message. Match its language and keep it natural.\n\nMessage:\n{text}', keywords: ['respond', 'email', 'answer'] },
  { id: 'bullet-list', name: 'Make a Bullet List', description: 'Turn text into concise bullet points', template: 'Turn the following text into a concise bullet list:\n\n{text}', keywords: ['bullets', 'list', 'points'] },
];

/** URLs longer than this are not passed via ?q=; the prompt is copied to the clipboard instead. */
const MAX_WEB_URL_LENGTH = 6000;

export function parseCustomAiCommands(raw: string | undefined): AiCommandDef[] {
  if (!raw) return [];
  try {
    const parsed = JSON.parse(raw);
    if (!Array.isArray(parsed)) return [];
    return parsed
      .filter((c) => c && typeof c.id === 'string' && typeof c.name === 'string' && typeof c.template === 'string')
      .map((c) => ({
        id: c.id,
        name: c.name,
        description: typeof c.description === 'string' && c.description ? c.description : 'Custom AI command',
        template: c.template,
        provider: AI_PROVIDERS.some((p) => p.id === c.provider) ? c.provider : undefined,
        custom: true,
      }));
  } catch {
    return [];
  }
}

export function serializeCustomAiCommands(list: AiCommandDef[]): string {
  return JSON.stringify(list.map(({ id, name, description, template, provider }) => ({ id, name, description, template, provider })));
}

// Latest launcher settings, pushed in by LauncherApp so code outside React state
// (root commands, screenshot actions) sees the user's provider/language choices.
let aiSettings: Record<string, string> = {};
export function setAiSettingsSnapshot(settings: Record<string, string>) {
  aiSettings = settings ?? {};
}

export function getAiProvider(settings: Record<string, string> = aiSettings): AiProvider {
  const v = settings[AI_SETTING_PROVIDER];
  return v === 'chatgpt' || v === 'claude' || v === 'gemini' ? v : 'gemini';
}

export function getAiLanguage(settings: Record<string, string> = aiSettings): string {
  return (settings[AI_SETTING_LANGUAGE] || '').trim() || 'English';
}

export function providerName(p: AiProvider): string {
  return AI_PROVIDERS.find((x) => x.id === p)?.name ?? p;
}

export function templateUsesInput(template: string): { clipboard: boolean; query: boolean } {
  return {
    clipboard: template.includes('{clipboard}') || template.includes('{text}'),
    query: template.includes('{query}') || template.includes('{text}'),
  };
}

export function buildAiPrompt(
  template: string,
  values: { clipboard?: string; query?: string; language?: string },
): string {
  const clip = values.clipboard ?? '';
  const q = values.query ?? '';
  const text = q.trim() ? q : clip;
  const map: Record<string, string> = { text, clipboard: clip, query: q, language: values.language || 'English' };
  // Single pass so placeholder-looking text inside the clipboard is left untouched
  return template.replace(/\{(text|clipboard|query|language)\}/g, (_, k: string) => map[k]).trim();
}

/** Sends a prompt to the chosen provider and returns a user-facing status message. */
export async function sendToAi(provider: AiProvider, prompt: string): Promise<string> {
  if (provider === 'gemini') {
    const res = await callBridge<{ ok: boolean; message: string }>('gemini.ask', { prompt });
    return res?.message || 'Sent to Gemini';
  }
  const name = providerName(provider);
  const base = provider === 'chatgpt' ? 'https://chatgpt.com/?q=' : 'https://claude.ai/new?q=';
  const home = provider === 'chatgpt' ? 'https://chatgpt.com/' : 'https://claude.ai/new';
  const url = base + encodeURIComponent(prompt);
  if (url.length <= MAX_WEB_URL_LENGTH) {
    await callBridge('quicklinks.open', { url });
    return `Opened ${name}`;
  }
  await callBridge('clipboard.copyText', { text: prompt });
  await callBridge('quicklinks.open', { url: home });
  return `Prompt is long: copied to clipboard. Paste it into ${name} (Ctrl+V)`;
}

/**
 * Runs an AI command: reads the clipboard when the template needs it, builds the
 * prompt and sends it. Returns a status message for a toast.
 */
export async function runAiCommand(
  cmd: AiCommandDef,
  opts: { query?: string; provider?: AiProvider } = {},
): Promise<string> {
  const settings = aiSettings;
  const uses = templateUsesInput(cmd.template);
  const query = opts.query ?? '';
  let clipboard = '';
  const needsClipboard = cmd.template.includes('{clipboard}') || (cmd.template.includes('{text}') && !query.trim());
  if (needsClipboard) {
    clipboard = (await callBridge<string>('clipboard.readText').catch(() => '')) || '';
    if (!clipboard.trim()) return 'Clipboard has no text. Copy some text first or type it in the search bar.';
  }
  if (uses.query && !uses.clipboard && !query.trim()) return `Type some text for "${cmd.name}" first`;
  const prompt = buildAiPrompt(cmd.template, { clipboard, query, language: getAiLanguage(settings) });
  return sendToAi(opts.provider ?? cmd.provider ?? getAiProvider(settings), prompt);
}

export function findAiPreset(id: string): AiCommandDef | undefined {
  return AI_PRESETS.find((p) => p.id === id);
}

/** "Ask AI about clipboard": the typed question followed by the clipboard text. */
export async function askAiAboutClipboard(question: string, provider?: AiProvider): Promise<string> {
  // Neutralise braces in the typed question so it is not treated as a template
  const q = question.trim().replace(/\{/g, '(').replace(/\}/g, ')');
  return runAiCommand(
    { id: 'ask-clipboard', name: 'Ask AI About Clipboard', description: '', template: q ? `${q}\n\n{clipboard}` : 'Help me with the following:\n\n{clipboard}' },
    { provider },
  );
}

/** Screenshot flow: copy the image to the clipboard, open the provider and ask the user to paste. */
export async function askAiAboutImage(copyImage: () => Promise<unknown>, provider: AiProvider = getAiProvider()): Promise<string> {
  await copyImage();
  if (provider === 'gemini') {
    await callBridge('gemini.ask', { prompt: '', autoSubmit: false });
    return 'Screenshot copied. Paste it into Gemini (Ctrl+V)';
  }
  await callBridge('quicklinks.open', { url: provider === 'chatgpt' ? 'https://chatgpt.com/' : 'https://claude.ai/new' });
  return `Screenshot copied. Paste it into ${providerName(provider)} (Ctrl+V)`;
}
