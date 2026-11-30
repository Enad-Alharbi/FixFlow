import { Component, computed, inject, input, output, signal } from '@angular/core';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconStar,
  IconStarFilled,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { RequestDetails, RequestsApi } from './requests.api';

/**
 * D11: after Closed the requester rates the service once (1–5 stars, optional comment); afterwards everyone who can
 * open the request sees the rating. The stars are radio buttons, so the keyboard and screen readers work as usual.
 */
@Component({
  selector: 'app-rating-panel',
  imports: [
    ReactiveFormsModule,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    Field,
    FieldInput,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2>{{ t('requests.rating.title') }}</h2>
      @if (request().rating; as rating) {
        <p
          class="stars shown"
          [attr.aria-label]="t('requests.rating.value', { stars: rating.stars })"
        >
          @for (n of scale; track n) {
            <tabler-icon [icon]="n <= rating.stars ? icons.on : icons.off" aria-hidden="true" />
          }
        </p>
        @if (rating.comment) {
          <p class="comment" dir="auto">{{ rating.comment }}</p>
        }
      } @else {
        <form class="form" (submit)="submit($event)" novalidate>
          <fieldset>
            <legend>{{ t('requests.rating.question') }}</legend>
            <div class="stars">
              @for (n of scale; track n) {
                <input
                  class="visually-hidden"
                  type="radio"
                  name="stars"
                  [id]="'star-' + n"
                  [value]="n"
                  [checked]="stars() === n"
                  (change)="stars.set(n)"
                />
                <label [for]="'star-' + n" [class.on]="n <= stars()">
                  <tabler-icon [icon]="n <= stars() ? icons.on : icons.off" aria-hidden="true" />
                  <span class="visually-hidden">{{
                    t('requests.rating.value', { stars: n })
                  }}</span>
                </label>
              }
            </div>
            @if (starsError(); as key) {
              <p class="error">{{ t(key) }}</p>
            }
          </fieldset>
          <app-field
            [label]="t('requests.rating.comment')"
            [hint]="t('requests.rating.commentHint')"
          >
            <textarea
              appInput
              rows="3"
              dir="auto"
              [maxLength]="1000"
              [formControl]="comment"
            ></textarea>
          </app-field>
          <div role="alert">
            @if (alertKey(); as key) {
              <p class="alert">
                <tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(key) }}
              </p>
            }
          </div>
          <div>
            <button appButton variant="primary" type="submit" [loading]="saving()">
              {{ t('requests.rating.submit') }}
            </button>
          </div>
        </form>
      }
    </ng-container>
  `,
  styles: `
    :host,
    .form {
      display: grid;
      gap: var(--space-3);
    }

    h2 {
      font-size: var(--fs-xl);
    }

    fieldset {
      display: grid;
      gap: var(--space-2);
      margin: 0;
      padding: 0;
      border: 0;
    }

    legend {
      padding: 0;
      font-weight: var(--fw-semibold);
    }

    .stars {
      display: flex;
      gap: var(--space-1);
      margin: 0;
      color: var(--color-accent);
      font-size: var(--fs-2xl);
    }

    label {
      display: inline-flex;
      padding: var(--space-1);
      color: var(--color-text-muted);
      cursor: pointer;
    }

    label.on {
      color: var(--color-accent);
    }

    input:focus-visible + label {
      outline: var(--focus-ring-width) solid var(--color-accent);
      outline-offset: var(--focus-ring-width);
    }

    .comment {
      margin: 0;
      white-space: pre-line;
      overflow-wrap: anywhere;
    }

    .error {
      margin: 0;
      color: var(--color-danger);
      font-size: var(--fs-sm);
    }
  `,
})
export class RatingPanel {
  private readonly api = inject(RequestsApi);
  private readonly apiErrors = inject(ApiErrors);

  readonly request = input.required<RequestDetails>();
  readonly rated = output<RequestDetails>();

  protected readonly scale = [1, 2, 3, 4, 5];
  protected readonly stars = signal(0);
  protected readonly comment = new FormControl('', { nonNullable: true });
  protected readonly saving = signal(false);
  private readonly error = signal<unknown>(null);
  private readonly submitted = signal(false);
  protected readonly icons = { on: IconStarFilled, off: IconStar, alert: IconAlertTriangle };

  protected readonly starsError = computed(() => {
    const server = serverFieldCodes(this.error())['stars'];
    const code = server ?? (this.submitted() && !this.stars() ? 'request.rating_invalid' : null);
    return code ? this.apiErrors.codeKey(code) : null;
  });

  protected alertKey(): string | null {
    const error = this.error();
    return error && !serverFieldCodes(error)['stars'] ? this.apiErrors.key(error) : null;
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.error.set(null);
    if (!this.stars() || this.saving()) return;

    this.saving.set(true);
    try {
      const comment = this.comment.value.trim() || null;
      this.rated.emit(await this.api.rate(this.request().id, this.stars(), comment));
    } catch (error) {
      this.error.set(error);
    } finally {
      this.saving.set(false);
    }
  }
}
