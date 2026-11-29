import {
  Component,
  ElementRef,
  OnInit,
  afterNextRender,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';

const NAME_MAX = 100; // Category.NameMaxLength and Location.NameMaxLength in the API

/**
 * One name field and a button: adding a category or a place, or renaming one in place. The parent passes the API
 * call; this shows the API's field error under the field (e.g. "already exists") and any other error as the
 * same message. Escape cancels an inline edit.
 */
@Component({
  selector: 'app-name-form',
  imports: [ReactiveFormsModule, TranslocoDirective, Button, Field, FieldInput],
  template: `
    <form
      class="name-form"
      (submit)="submit($event)"
      (keydown.escape)="cancellable() && cancelled.emit()"
      novalidate
      *transloco="let t"
    >
      <app-field [label]="label()" [error]="error() ? t(error()!) : null">
        <input #field appInput [formControl]="name" dir="auto" [attr.maxlength]="max" />
      </app-field>
      <div class="buttons">
        <button appButton variant="primary" type="submit" [loading]="busy()">
          {{ submitLabel() }}
        </button>
        @if (cancellable()) {
          <button appButton type="button" (click)="cancelled.emit()">
            {{ t('common.cancel') }}
          </button>
        }
      </div>
    </form>
  `,
  styles: `
    @use 'styles/breakpoints' as bp;

    .name-form {
      display: grid;
      gap: var(--space-3);
      align-items: start;

      @include bp.from(md) {
        grid-template-columns: minmax(0, 1fr) auto;
      }
    }

    // Lines the buttons up with the input, below the field label.
    .buttons {
      display: flex;
      gap: var(--space-2);

      @include bp.from(md) {
        padding-block-start: calc(var(--fs-sm) * var(--leading-body) + var(--space-2));
      }
    }
  `,
})
export class NameForm implements OnInit {
  private readonly apiErrors = inject(ApiErrors);

  readonly label = input.required<string>();
  readonly submitLabel = input.required<string>();
  readonly value = input('');
  /** Off for the always-visible "add" form; on for inline rename and add-inside (which also take focus). */
  readonly cancellable = input(true);
  /** The API call; resolve = saved. */
  readonly action = input.required<(name: string) => Promise<unknown>>();
  readonly cancelled = output<void>();

  protected readonly name = new FormControl('', { nonNullable: true });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly max = NAME_MAX;
  private readonly field = viewChild.required<ElementRef<HTMLInputElement>>('field');

  constructor() {
    afterNextRender(() => {
      if (this.cancellable()) this.field().nativeElement.select();
    });
    this.name.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.error.set(null));
  }

  ngOnInit(): void {
    this.name.setValue(this.value());
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    const name = this.name.value.trim();
    if (!name) {
      this.error.set('errors.validation.required');
      return;
    }
    if (this.busy()) return;
    this.busy.set(true);
    try {
      await this.action()(name);
      if (!this.cancellable()) this.name.reset(''); // ready for the next one
    } catch (error) {
      const code = serverFieldCodes(error)['name'];
      this.error.set(code ? this.apiErrors.codeKey(code) : this.apiErrors.key(error));
    } finally {
      this.busy.set(false);
    }
  }
}
