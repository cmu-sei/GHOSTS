import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Component } from '@angular/core';
import { HelpService, pageOf } from '../../../core/services/help.service';
import { GuideComponent } from './guide.component';
import { CONCEPTS, GLOSSARY, PAGES } from './help-content';

@Component({ template: '' })
class Blank {}

describe('GuideComponent', () => {
  let fixture: ComponentFixture<GuideComponent>;
  let help: HelpService;
  let el: HTMLElement;

  const render = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
  };
  const text = (selector: string) => Array.from(el.querySelectorAll(selector)).map(e => e.textContent?.trim());
  const search = (words: string) => {
    const input = el.querySelector<HTMLInputElement>('.search input')!;
    input.value = words;
    input.dispatchEvent(new Event('input'));
  };

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [GuideComponent],
      providers: [provideRouter([{ path: 'machines', component: Blank }])]
    }).compileComponents();
    fixture = TestBed.createComponent(GuideComponent);
    document.body.appendChild(fixture.nativeElement); // focus needs the element in the document
    help = TestBed.inject(HelpService);
    el = fixture.nativeElement;
    await render();
  });

  afterEach(() => fixture.nativeElement.remove());

  it('renders nothing until it is opened', () => {
    expect(el.querySelector('.guide')).toBeNull();
  });

  it('opens as a labelled, non-modal dialog with the search focused', async () => {
    help.show();
    await render();
    const guide = el.querySelector('.guide')!;
    expect(guide.getAttribute('role')).toBe('dialog');
    expect(guide.getAttribute('aria-modal')).toBe('false');
    expect(el.querySelector('#' + guide.getAttribute('aria-labelledby'))?.textContent).toContain('Guide');
    expect(document.activeElement).toBe(el.querySelector('.search input'));
  });

  it('shows the three sections, On This Page first', async () => {
    help.show();
    await render();
    expect(text('.tabs [role=tab]')).toEqual(['On This Page', 'How It Works', 'Glossary']);
    expect(el.querySelector('[role=tab][aria-selected=true]')?.textContent).toContain('On This Page');
    expect(el.querySelector('.display')?.textContent).toBe(PAGES.home.name);
    expect(el.querySelectorAll('.steps li').length).toBe(PAGES.home.steps.length);
  });

  it('describes the page the person is on', async () => {
    await TestBed.inject(Router).navigateByUrl('/machines');
    help.show();
    await render();
    expect(el.querySelector('.display')?.textContent).toBe('Machines');
    expect(el.querySelector('.lead')?.textContent).toBe(PAGES.machines.lead);
  });

  it('switches to How It Works and the Glossary', async () => {
    help.show();
    await render();
    el.querySelectorAll<HTMLButtonElement>('.tabs [role=tab]')[1].click();
    await render();
    expect(text('.how .c-title')).toEqual(CONCEPTS.map(c => c.title));
    el.querySelectorAll<HTMLButtonElement>('.tabs [role=tab]')[2].click();
    await render();
    const terms = text('.glossary dt');
    expect(terms.length).toBe(GLOSSARY.length);
    expect(terms).toEqual([...terms].sort((a, b) => a!.localeCompare(b!)));
  });

  it('searches pages, concepts and the glossary at once', async () => {
    help.show();
    await render();
    search('check-in');
    await render();
    expect(el.querySelector('.tabs')).toBeNull();
    expect(text('.results .rule')).toEqual(['Glossary', 'How It Works', 'Pages']);
    expect(text('.results dt')).toContain('Check-in');
    expect(text('.results .c-title')).toContain('Machine Groups');
  });

  it('says so when nothing matches, and brings the sections back when the search is cleared', async () => {
    help.show();
    await render();
    search('zzzz');
    await render();
    expect(el.querySelector('.nothing')?.textContent).toContain('Nothing matches “zzzz”');
    search('');
    await render();
    expect(el.querySelector('.tabs')).not.toBeNull();
  });

  it('closes from its button and gives focus back to the opener', async () => {
    const opener = document.body.appendChild(document.createElement('button'));
    opener.focus();
    help.show();
    await render();
    el.querySelector<HTMLButtonElement>('.close')!.click();
    await render();
    expect(el.querySelector('.guide')).toBeNull();
    expect(document.activeElement).toBe(opener);
    opener.remove();
  });
});

describe('help content', () => {
  it('has a page for every route in the app', () => {
    const urls = ['/', '/objectives', '/scenarios', '/scenarios/1', '/executions', '/executions/new', '/executions/1',
      '/executions/1/map', '/assessment', '/machines', '/machine-groups', '/timelines', '/timelines/new', '/npcs',
      '/npcs/1', '/n8n-workflows', '/activities', '/activities/dynamic', '/social', '/users', '/login', '/no-access'];
    const pages = new Set(urls.map(pageOf));
    expect([...pages].sort() as string[]).toEqual(Object.keys(PAGES).sort());
    for (const page of Object.values(PAGES)) {
      expect(page.lead).toBeTruthy();
      expect(page.steps.length).toBeGreaterThan(0);
    }
  });

  it('gives every concept and term its own id', () => {
    const ids = [...CONCEPTS.map(c => c.id), ...GLOSSARY.map(t => 'term-' + t.id)];
    expect(new Set(ids).size).toBe(ids.length);
    expect(new Set(GLOSSARY.map(t => t.term)).size).toBe(GLOSSARY.length);
  });
});
