import { ChangeDetectionStrategy, Component, ElementRef, afterRenderEffect, computed, inject, viewChild } from '@angular/core';
import { GuideSection, HelpService } from '../../../core/services/help.service';
import { CONCEPTS, GLOSSARY, PAGES, Term } from './help-content';

/**
 * The Guide: help that slides in beside the work without blocking it. What this page is for, how GHOSTS works, and
 * every term it uses, with one search across all three. The app shell hosts it once and loads it on first use; its
 * keys (`?` to open, Escape to close) are HelpService's, so they work before it has loaded.
 */
@Component({
  selector: 'app-guide',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './guide.component.html',
  styleUrl: './guide.component.scss'
})
export class GuideComponent {
  protected readonly help = inject(HelpService);
  private readonly search = viewChild<ElementRef<HTMLInputElement>>('search');
  private readonly body = viewChild<ElementRef<HTMLElement>>('body');

  protected readonly sections: { id: GuideSection; label: string }[] = [
    { id: 'page', label: 'On This Page' },
    { id: 'how', label: 'How It Works' },
    { id: 'glossary', label: 'Glossary' }
  ];
  protected readonly concepts = CONCEPTS;
  protected readonly glossary = [...GLOSSARY].sort((a, b) => a.term.localeCompare(b.term));
  protected readonly letters = this.glossary.reduce<{ letter: string; terms: Term[] }[]>((groups, term) => {
    const letter = term.term[0].toUpperCase();
    const last = groups.at(-1);
    if (last?.letter === letter) {
      last.terms.push(term);
    } else {
      groups.push({ letter, terms: [term] });
    }
    return groups;
  }, []);

  protected readonly pageHelp = computed(() => PAGES[this.help.page()]);

  protected readonly results = computed(() => {
    const words = this.help.query().trim().toLowerCase();
    if (!words) {
      return null;
    }
    const has = (...texts: string[]) => texts.some(t => t.toLowerCase().includes(words));
    const terms = this.glossary.filter(t => has(t.term, t.definition, t.where));
    const concepts = this.concepts.filter(c => has(c.title, ...c.body, ...(c.points ?? []).flatMap(pt => [pt.lead, pt.body])));
    const pages = Object.values(PAGES).filter(p => has(p.name, p.lead, ...p.steps, p.done ?? '', ...(p.notes ?? [])));
    return { terms, concepts, pages, count: terms.length + concepts.length + pages.length };
  });

  private wasOpen = false;

  constructor() {
    // Opening focuses the search; opening at a concept or term scrolls to it.
    afterRenderEffect(() => {
      const open = this.help.open();
      const focus = this.help.focus();
      this.help.section();
      const input = this.search()?.nativeElement;
      if (!open) {
        this.wasOpen = false;
      } else if (!this.wasOpen && input) {
        // Only once the box is there: the effect can run before the drawer is drawn, and runs again when it is.
        input.focus({ preventScroll: true });
        this.wasOpen = true;
      }
      if (open && focus) {
        this.body()?.nativeElement.querySelector(`[data-id="${focus}"]`)?.scrollIntoView({ block: 'start' });
      } else if (open) {
        this.body()?.nativeElement.scrollTo({ top: 0 });
      }
    });
  }

  protected pick(section: GuideSection): void {
    this.help.focus.set(null);
    this.help.section.set(section);
  }

  protected jump(letter: string): void {
    this.body()?.nativeElement.querySelector(`[data-id="letter-${letter}"]`)?.scrollIntoView({ block: 'start', behavior: 'smooth' });
  }

  protected searched(event: Event): void {
    this.help.query.set((event.target as HTMLInputElement).value);
  }
}
