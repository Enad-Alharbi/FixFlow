import { httpResource } from '@angular/common/http';
import { Component, computed, effect, inject, input, output, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective } from '@jsverse/transloco';
import { IconAlertTriangle, IconUserCheck, TablerIconComponent } from '@tabler/icons-angular';
import { apiErrorCode, ApiErrors } from '../../core/http/api-error';
import { serverFieldCodes } from '../../core/forms/coded';
import { Button } from '../../shared/ui/button/button';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { RequestDetails, RequestsApi, TECHNICIANS_URL, TechnicianItem } from './requests.api';

/**
 * Supervisor: assign or reassign a request (D28). Each technician shows their open work, so the choice is made with
 * the workload in view. The API checks eligibility and the version; this only offers the eligible list.
 */
@Component({
  selector: 'app-assign-panel',
  imports: [
    ReactiveFormsModule,
    TranslocoDirective,
    TablerIconComponent,
    Button,
    Field,
    FieldInput,
  ],
  template: `
    <form class="assign" (submit)="submit($event)" novalidate *transloco="let t">
      <app-field [label]="t('requests.assign.label')" [error]="fieldError(t)">
        <select appInput [formControl]="technician">
          <option value="">{{ t('requests.form.choose') }}</option>
          @for (tech of technicians.value() ?? []; track tech.id) {
            <option [value]="tech.id" [disabled]="tech.id === request().technician?.id">
              {{
                t(
                  tech.id === request().technician?.id
                    ? 'requests.assign.optionCurrent'
                    : 'requests.assign.option',
                  { name: tech.displayName, count: tech.openCount }
                )
              }}
            </option>
          }
        </select>
      </app-field>
      @if (technicians.hasValue() && technicians.value().length === 0) {
        <p class="hint">{{ t('requests.assign.none') }}</p>
      }
      <div role="alert">
        @if (alertKey(); as key) {
          <p class="alert"><tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(key) }}</p>
        }
      </div>
      <button appButton variant="primary" type="submit" [loading]="saving()">
        <tabler-icon [icon]="icons.assign" aria-hidden="true" />{{
          t(request().technician ? 'requests.assign.reassign' : 'requests.assign.submit')
        }}
      </button>
    </form>
  `,
  styles: `
    .assign {
      display: grid;
      gap: var(--space-3);
    }

    .hint {
      margin: 0;
      color: var(--color-text-muted);
    }
  `,
})
export class AssignPanel {
  private readonly api = inject(RequestsApi);
  private readonly apiErrors = inject(ApiErrors);

  readonly request = input.required<RequestDetails>();
  readonly assigned = output<RequestDetails>();
  /** Someone changed the request first (409): the page reloads it. */
  readonly conflict = output();

  protected readonly technicians = httpResource<TechnicianItem[]>(() => {
    this.request(); // re-read the workload after every change to the request
    return TECHNICIANS_URL;
  });
  protected readonly technician = new FormControl('', { nonNullable: true });
  protected readonly saving = signal(false);
  private readonly error = signal<unknown>(null);
  private readonly submitted = signal(false);
  protected readonly icons = { assign: IconUserCheck, alert: IconAlertTriangle };

  private readonly fieldCode = computed(() => {
    const server = serverFieldCodes(this.error())['technicianId'];
    if (server) return server;
    return this.submitted() && !this.technician.value ? 'request.technician_invalid' : null;
  });

  constructor() {
    // A new version of the request (after assigning, or a reload) starts a fresh choice. The error stays: after a
    // conflict the page reloads the request, and the message says why the choice was cleared.
    effect(() => {
      this.request();
      this.technician.reset('');
      this.submitted.set(false);
    });
    this.technician.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.error.set(null));
  }

  protected fieldError(t: (key: string) => string): string | null {
    const code = this.fieldCode();
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  /** Errors that aren't about the field: already assigned, conflict, network. */
  protected alertKey(): string | null {
    const error = this.error();
    return error && !serverFieldCodes(error)['technicianId'] ? this.apiErrors.key(error) : null;
  }

  protected async submit(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.error.set(null);
    if (!this.technician.value || this.saving()) return;

    this.saving.set(true);
    try {
      const request = this.request();
      this.assigned.emit(
        await this.api.assign(request.id, this.technician.value, request.rowVersion),
      );
    } catch (error) {
      this.error.set(error);
      if (apiErrorCode(error) === 'concurrency.conflict') this.conflict.emit();
    } finally {
      this.saving.set(false);
    }
  }
}
