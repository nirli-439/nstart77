// Root-search commands contributed by the AI Commands and Recommended App Packs features.
import type { PersonalCommandDef } from './commands';
import { AI_PRESETS } from '../lib/aiCommands';

export const AI_AND_APP_PACK_COMMANDS: PersonalCommandDef[] = [
  {
    id: 'cmd:app-packs',
    title: 'Recommended App Packs',
    subtitle: 'One-click install curated app bundles (Essentials, Developer, AI Tools...) via Winget',
    category: 'Package Manager',
    icon: 'package',
    extensionId: 'app-packs',
    keywords: ['install', 'apps', 'bundle', 'pack', 'essentials', 'developer', 'setup', 'new pc', 'winget', 'download manager'],
    route: 'app-packs',
  },
  {
    id: 'cmd:ai-commands',
    title: 'AI Commands',
    subtitle: 'Summarize, rewrite, translate or explain clipboard text with Gemini, ChatGPT or Claude',
    category: 'AI',
    icon: 'sparkles',
    extensionId: 'ai-commands',
    keywords: ['ai', 'gpt', 'chatgpt', 'claude', 'gemini', 'prompt', 'summarize', 'rewrite', 'translate', 'custom'],
    route: 'ai-commands',
  },
  {
    id: 'cmd:ai-ask-clipboard',
    title: 'Ask AI About Clipboard',
    subtitle: 'Send your clipboard text to your default AI provider',
    category: 'AI',
    icon: 'sparkles',
    extensionId: 'ai-commands',
    keywords: ['ai', 'clipboard', 'ask', 'gpt', 'claude', 'gemini'],
    aiCommand: 'ask-clipboard',
  },
  ...AI_PRESETS.map<PersonalCommandDef>((p) => ({
    id: `cmd:ai-${p.id}`,
    title: `AI: ${p.name}`,
    subtitle: `${p.description} (clipboard text)`,
    category: 'AI',
    icon: 'sparkles',
    extensionId: 'ai-commands',
    keywords: ['ai', 'clipboard', p.name.toLowerCase(), ...(p.keywords ?? [])],
    aiCommand: p.id,
  })),
];
