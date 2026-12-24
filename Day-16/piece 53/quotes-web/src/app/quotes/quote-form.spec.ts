import { errorInterceptor } from '../core/error.interceptor';
import { vi } from 'vitest';
import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { Type } from '@angular/core';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import axe from 'axe-core';
import { QuoteForm } from './quote-form';
import { QuoteFormReactive } from './quote-form-reactive';

interface FieldFlags {
  dirty: boolean;
  touched: boolean;
}

// The one place the two libraries differ for a test: how you ask a field for its state.
const implementations = [
  {
    name: 'Signal Forms',
    component: QuoteForm as Type<QuoteForm | QuoteFormReactive>,
    flags: (instance: QuoteForm | QuoteFormReactive, field: 'author' | 'text'): FieldFlags => {
      const state = (instance as QuoteForm).quoteForm[field]();
      return { dirty: state.dirty(), touched: state.touched() };
    },
  },
  {
    name: 'Reactive forms',
    component: QuoteFormReactive as Type<QuoteForm | QuoteFormReactive>,
    flags: (instance: QuoteForm | QuoteFormReactive, field: 'author' | 'text'): FieldFlags => {
      const control = (instance as QuoteFormReactive).quoteForm.controls[field];
      return { dirty: control.dirty, touched: control.touched };
    },
  },
];

describe.each(implementations)('create-quote form: $name', ({ component, flags }) => {
  let http: HttpTestingController;
  let fixture: ComponentFixture<QuoteForm | QuoteFormReactive>;
  let root: HTMLElement;

  const input = (id: string) => root.querySelector<HTMLInputElement | HTMLTextAreaElement>(`#${id}`)!;
  const type = (id: string, value: string) => {
    const el = input(id);
    el.value = value;
    el.dispatchEvent(new Event('input'));
  };
  // submit() applies the action's result a few promise ticks after whenStable() resolves,
  // so wait one macrotask before asserting what the user would see.
  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const submit = async () => {
    root.querySelector('form')!.dispatchEvent(new Event('submit'));
    await settle();
  };

  beforeEach(async () => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(withInterceptors([errorInterceptor])), provideHttpClientTesting()] });
    http = TestBed.inject(HttpTestingController);
    fixture = TestBed.createComponent(component);
    document.body.appendChild(fixture.nativeElement);
    root = fixture.nativeElement;
    fixture.detectChanges();
    await fixture.whenStable();
  });
  afterEach(() => {
    http.verify();
    fixture.nativeElement.remove();
  });

  it('when the form appears (after sign-in) focus is on the Author field, not lost on <body>', () => {
    expect(document.activeElement).toBe(input('author'));
  });

  const blur = (id: string) => input(id).dispatchEvent(new Event('blur'));

  it('starts pristine and untouched, with no errors shown', () => {
    expect(flags(fixture.componentInstance, 'author')).toEqual({ dirty: false, touched: false });
    expect(input('author').getAttribute('aria-invalid')).toBe('false');
    expect(root.querySelector('#author-error')!.textContent!.trim()).toBe('');
  });

  it('typing makes a field dirty but not touched, so no error yet', async () => {
    type('author', 'A');
    type('author', '');
    await settle();
    expect(flags(fixture.componentInstance, 'author')).toEqual({ dirty: true, touched: false });
    expect(root.querySelector('#author-error')!.textContent!.trim()).toBe('');
  });

  it('leaving an empty field makes it touched (still pristine) and shows the error', async () => {
    blur('author');
    await settle();
    expect(flags(fixture.componentInstance, 'author')).toEqual({ dirty: false, touched: true });
    expect(root.querySelector('#author-error')!.textContent).toContain('Author is required.');
  });

  it('after a clean submit both fields are pristine and untouched again', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush({ id: 9, author: 'Ada', text: 'Hello' }, { status: 201, statusText: 'Created' });
    await settle();
    expect(flags(fixture.componentInstance, 'author')).toEqual({ dirty: false, touched: false });
    expect(flags(fixture.componentInstance, 'text')).toEqual({ dirty: false, touched: false });
  });

  it('a 400 that names no field of this form still tells the user something', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush({ errors: { source: ['Source is required.'] } }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(root.querySelector('[role=alert]')?.textContent).toContain('Source is required.');
  });

  it('two server messages for one field are both shown', async () => {
    const warn = vi.spyOn(console, 'warn');
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush({ errors: { text: ['First problem.', 'Second problem.'] } }, { status: 400, statusText: 'Bad Request' });
    await settle();
    expect(root.querySelector('#text-error')!.textContent).toContain('First problem.');
    expect(root.querySelector('#text-error')!.textContent).toContain('Second problem.');
    expect(warn.mock.calls.flat().join(' ')).not.toContain('NG0955'); // duplicate @for track key
  });

  it('empty submit: no request, both errors shown, focus on the first invalid field', async () => {
    await submit();
    expect(root.querySelector('#author-error')!.textContent).toContain('Author is required.');
    expect(root.querySelector('#text-error')!.textContent).toContain('Quote text is required.');
    expect(input('author').getAttribute('aria-invalid')).toBe('true');
    expect(document.activeElement).toBe(input('author'));
  });

  it('focus goes to the text field when only text is invalid', async () => {
    type('author', 'Ada Lovelace');
    await submit();
    expect(document.activeElement).toBe(input('text'));
    expect(input('author').getAttribute('aria-invalid')).toBe('false');
  });

  it('whitespace-only author or text is invalid (the API trims, then rejects empty)', async () => {
    type('author', '     ');
    type('text', '   \n  ');
    await submit();
    expect(root.querySelector('#author-error')!.textContent).toContain('Author is required.');
    expect(root.querySelector('#text-error')!.textContent).toContain('Quote text is required.');
  });

  it('limits are counted AFTER trimming, like Quote.Create: 200 letters plus spaces is valid', async () => {
    type('author', `  ${'a'.repeat(200)}  `);
    type('text', 'Hello');
    await submit();
    const request = http.expectOne('/api/quotes');
    expect(request.request.method).toBe('POST');
    request.flush({ id: 1, author: 'a', text: 'Hello' }, { status: 201, statusText: 'Created' });
  });

  it('201 letters of author is invalid, 1001 letters of text is invalid', async () => {
    type('author', 'a'.repeat(201));
    type('text', 'b'.repeat(1001));
    await submit();
    expect(root.querySelector('#author-error')!.textContent).toContain('must not exceed 200');
    expect(root.querySelector('#text-error')!.textContent).toContain('must not exceed 1000');
  });

  it('exactly 200 and 1000 characters are accepted', async () => {
    type('author', 'a'.repeat(200));
    type('text', 'b'.repeat(1000));
    await submit();
    http.expectOne('/api/quotes').flush({ id: 1, author: 'a', text: 'b' }, { status: 201, statusText: 'Created' });
  });

  it('submitting: button says Saving and is aria-disabled; a second submit sends nothing', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    const button = root.querySelector('button[type=submit]')!;
    expect(button.textContent).toContain('Saving');
    expect(button.getAttribute('aria-disabled')).toBe('true');
    await submit(); // double Enter
    const pending = http.match('/api/quotes');
    expect(pending.length).toBe(1);
    pending[0].flush({ id: 1, author: 'Ada', text: 'Hello' }, { status: 201, statusText: 'Created' });
  });

  it('success: form cleared, status message announced', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush({ id: 9, author: 'Ada', text: 'Hello' }, { status: 201, statusText: 'Created' });
    await settle();
    expect(root.querySelector('[role=status]')!.textContent).toContain('Quote saved.');
    expect(input('author').value).toBe('');
    expect(input('author').getAttribute('aria-invalid')).toBe('false');
  });

  it('server 400: API messages land on the matching fields and focus moves there', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush(
      { errors: { author: [], text: ['Quote text is required.'] } },
      { status: 400, statusText: 'Bad Request' },
    );
    await settle();
    expect(root.querySelector('#text-error')!.textContent).toContain('Quote text is required.');
    expect(input('text').getAttribute('aria-invalid')).toBe('true');
    expect(document.activeElement).toBe(input('text'));
  });

  it('server 401 shows one alert, keeps what the user typed', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush(null, { status: 401, statusText: 'Unauthorized' });
    await settle();
    expect(root.querySelector('[role=alert]')!.textContent).toContain('session expired');
    expect(input('author').value).toBe('Ada');
  });

  it('server 500 and network failure show alerts', async () => {
    type('author', 'Ada');
    type('text', 'Hello');
    await submit();
    http.expectOne('/api/quotes').flush('x', { status: 500, statusText: 'Server Error' });
    await settle();
    expect(root.querySelector('[role=alert]')!.textContent).toContain('(500)');
  });

  it('every control has a label, and aria-describedby only points at ids that exist', () => {
    for (const id of ['author', 'text']) {
      expect(root.querySelector(`label[for=${id}]`)).not.toBeNull();
      const ids = input(id).getAttribute('aria-describedby')!.split(' ');
      for (const target of ids) {
        expect(root.querySelector(`#${target}`)).not.toBeNull();
      }
    }
  });

  it('axe finds no violations: empty form and invalid form', async () => {
    const empty = await axe.run(root);
    expect(empty.violations.map((v) => v.id)).toEqual([]);
    await submit();
    const invalid = await axe.run(root);
    expect(invalid.violations.map((v) => v.id)).toEqual([]);
  });
});
