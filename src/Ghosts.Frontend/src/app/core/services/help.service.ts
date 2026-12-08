import { Injectable, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router } from '@angular/router';
import { filter, map } from 'rxjs';

export type GuideSection = 'page' | 'how' | 'glossary';

/** The pages the Guide can describe, one per screen a person can reach. */
export type PageId =
  | 'home' | 'objectives' | 'scenarios' | 'scenario'
  | 'executions' | 'executionNew' | 'execution' | 'executionMap' | 'assessment'
  | 'machines' | 'machineGroups' | 'timelines' | 'timelineEditor'
  | 'npcs' | 'npc' | 'activities' | 'liveNetwork' | 'social'
  | 'workflows' | 'users' | 'login' | 'noAccess';

/** First path segment to the page it shows, for the routes with one screen. */
const SINGLE: Record<string, PageId> = {
  objectives: 'objectives',
  assessment: 'assessment',
  machines: 'machines',
  'machine-groups': 'machineGroups',
  'n8n-workflows': 'workflows',
  social: 'social',
  users: 'users',
  login: 'login',
  'no-access': 'noAccess'
};

/** The page a URL shows, for the Guide's "On This Page". Follows app.routes.ts and each feature's routes. */
export function pageOf(url: string): PageId {
  const [first, second, third] = url.split(/[?#]/)[0].split('/').filter(Boolean);
  switch (first) {
    case undefined:
      return 'home';
    case 'scenarios':
      return second ? 'scenario' : 'scenarios';
    case 'executions':
      return !second ? 'executions' : second === 'new' ? 'executionNew' : third === 'map' ? 'executionMap' : 'execution';
    case 'timelines':
      return second ? 'timelineEditor' : 'timelines';
    case 'npcs':
      return second ? 'npc' : 'npcs';
    case 'activities':
      return second === 'dynamic' ? 'liveNetwork' : 'activities';
    default:
      return SINGLE[first] ?? 'home'; // an unknown path redirects home
  }
}

function editable(target: EventTarget | null): boolean {
  return target instanceof HTMLElement && (target.isContentEditable || ['INPUT', 'TEXTAREA', 'SELECT'].includes(target.tagName));
}

/** The Guide's state: whether it is open, on which section, what is searched, and the page the person is on. */
@Injectable({ providedIn: 'root' })
export class HelpService {
  private readonly router = inject(Router);

  readonly open = signal(false);
  readonly section = signal<GuideSection>('page');
  readonly query = signal('');
  /** A concept or term the Guide scrolls to and marks when it opens. */
  readonly focus = signal<string | null>(null);

  readonly page = toSignal(
    this.router.events.pipe(filter(e => e instanceof NavigationEnd), map(e => pageOf(e.urlAfterRedirects))),
    { initialValue: pageOf(this.router.url) }
  );

  private returnFocus: HTMLElement | null = null;

  /**
   * Opens the Guide on a section, at a concept or term if given. Focus goes back to `opener` when it closes, or to
   * whatever had focus. A menu item passes its menu's button, since the item itself is gone once the menu shuts.
   */
  show(section: GuideSection = 'page', focus: string | null = null, opener: HTMLElement | null = null): void {
    if (!this.open()) {
      this.returnFocus = opener ?? (document.activeElement instanceof HTMLElement ? document.activeElement : null);
    }
    this.section.set(section);
    this.query.set('');
    this.focus.set(focus);
    this.open.set(true);
  }

  close(): void {
    if (!this.open()) {
      return;
    }
    this.open.set(false);
    this.returnFocus?.focus();
    this.returnFocus = null;
  }

  toggle(): void {
    if (this.open()) {
      this.close();
    } else {
      this.show();
    }
  }

  /**
   * The Guide's keys: `?` opens or closes it from anywhere but a text field, Escape closes it. The app shell passes
   * every keydown here, so `?` works before the Guide itself has loaded.
   */
  key(event: KeyboardEvent): void {
    if (event.key === '?' && !event.ctrlKey && !event.metaKey && !event.altKey && !editable(event.target)) {
      event.preventDefault();
      this.toggle();
    } else if (event.key === 'Escape' && this.open()) {
      this.close();
    }
  }
}
