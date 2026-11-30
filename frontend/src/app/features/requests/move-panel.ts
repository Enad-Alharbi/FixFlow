import {
  Component,
  ElementRef,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconArrowBackUp,
  IconCircleCheck,
  IconCircleX,
  IconLock,
  IconPlayerPlay,
  IconTool,
  TablerIcon,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { serverFieldCodes } from '../../core/forms/coded';
import { apiErrorCode, ApiErrors } from '../../core/http/api-error';
import { Button, ButtonVariant } from '../../shared/ui/button/button';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { Field, FieldInput } from '../../shared/ui/field/field';
import {
  NOTE_MOVES,
  RequestDetails,
  RequestMove,
  RequestsApi,
  requestNumber,
} from './requests.api';

/** The moves this panel offers, in button order. Cancel stays with the details page (Phase 7). */
export const PANEL_MOVES: RequestMove[] = [
  'start',
  'resolve',
  'confirm',
  'notFixed',
  'close',
  'reject',
];

const NOTE_MAX = 1000; // RequestStatusChange.NoteMaxLength

const LOOK: Record<string, { icon: TablerIcon; variant: ButtonVariant }> = {
  start: { icon: IconPlayerPlay, variant: 'primary' },
  resolve: { icon: IconTool, variant: 'primary' },
  confirm: { icon: IconCircleCheck, variant: 'primary' },
  notFixed: { icon: IconArrowBackUp, variant: 'secondary' },
  close: { icon: IconLock, variant: 'secondary' },
  reject: { icon: IconCircleX, variant: 'danger' },
};

/**
 * Status moves (D29): one button per move the server allows now. Resolve, Not fixed and Reject need a note, so their
 * button opens a short form in place; Close (for a requester who doesn't answer) asks first.
 */
@Component({
  selector: 'app-move-panel',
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
      @if (noteFor(); as move) {
        <form class="note-form" (submit)="submit($event, move)" novalidate>
          <app-field
            [label]="t('requests.moves.' + move + '.noteLabel')"
            [hint]="t('requests.moves.' + move + '.noteHint')"
            [error]="noteError(t)"
          >
            <textarea
              #noteInput
              appInput
              rows="4"
              dir="auto"
              [maxLength]="noteMax"
              [formControl]="note"
            ></textarea>
          </app-field>
          <div class="row">
            <button
              appButton
              [variant]="look[move].variant"
              type="submit"
              [loading]="saving() === move"
            >
              {{ t('requests.moves.' + move + '.submit') }}
            </button>
            <button appButton variant="ghost" type="button" (click)="noteFor.set(null)">
              {{ t('common.cancel') }}
            </button>
          </div>
        </form>
      } @else {
        @for (move of moves(); track move) {
          <button
            appButton
            type="button"
            [variant]="look[move].variant"
            [loading]="saving() === move"
            (click)="choose(move)"
          >
            <tabler-icon [icon]="look[move].icon" aria-hidden="true" />{{
              t('requests.moves.' + move + '.button')
            }}
          </button>
        }
      }
      <div role="alert">
        @if (alertKey(); as key) {
          <p class="alert"><tabler-icon [icon]="alertIcon" aria-hidden="true" />{{ t(key) }}</p>
        }
      </div>
    </ng-container>
  `,
  styles: `
    :host,
    .note-form {
      display: grid;
      gap: var(--space-2);
    }

    .row {
      display: flex;
      flex-wrap: wrap;
      gap: var(--space-2);
    }
  `,
})
export class MovePanel {
  private readonly api = inject(RequestsApi);
  private readonly apiErrors = inject(ApiErrors);
  private readonly confirm = inject(Confirm);
  private readonly transloco = inject(TranslocoService);

  readonly request = input.required<RequestDetails>();
  readonly moved = output<{ request: RequestDetails; move: RequestMove }>();
  /** The request changed under us (409): the page reloads it. */
  readonly conflict = output();

  protected readonly moves = computed(() =>
    PANEL_MOVES.filter((m) => this.request().actions.includes(m)),
  );
  protected readonly noteFor = signal<RequestMove | null>(null);
  protected readonly note = new FormControl('', { nonNullable: true });
  protected readonly saving = signal<RequestMove | null>(null);
  private readonly error = signal<unknown>(null);
  private readonly submitted = signal(false);
  private readonly noteInput = viewChild<ElementRef<HTMLTextAreaElement>>('noteInput');
  protected readonly look = LOOK;
  protected readonly noteMax = NOTE_MAX;
  protected readonly alertIcon = IconAlertTriangle;

  constructor() {
    // A new version of the request closes the note form; the error stays, so a conflict still says why.
    effect(() => {
      this.request();
      this.noteFor.set(null);
    });
    // Opening the note form puts the cursor in it.
    effect(() => this.noteInput()?.nativeElement.focus());
    this.note.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.error.set(null));
  }

  protected noteError(t: (key: string) => string): string | null {
    const code =
      serverFieldCodes(this.error())['note'] ??
      (this.submitted() && !this.note.value.trim() ? 'request.note_required' : null);
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  protected alertKey(): string | null {
    const error = this.error();
    return error && !serverFieldCodes(error)['note'] ? this.apiErrors.key(error) : null;
  }

  protected async choose(move: RequestMove): Promise<void> {
    this.error.set(null);
    if (NOTE_MOVES.includes(move)) {
      this.note.reset('');
      this.submitted.set(false);
      this.noteFor.set(move);
      return;
    }
    if (move === 'close') {
      const ok = await this.confirm.ask({
        title: this.transloco.translate('requests.moves.close.confirmTitle', {
          number: requestNumber(this.request().number),
        }),
        message: this.transloco.translate('requests.moves.close.confirmMessage'),
        confirm: this.transloco.translate('requests.moves.close.button'),
      });
      if (!ok) return;
    }
    await this.run(move, null);
  }

  protected async submit(event: Event, move: RequestMove): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    const note = this.note.value.trim();
    if (!note || this.saving()) return;
    await this.run(move, note);
  }

  private async run(move: RequestMove, note: string | null): Promise<void> {
    this.saving.set(move);
    this.error.set(null);
    try {
      const request = await this.api.transition(this.request().id, move, note);
      this.moved.emit({ request, move });
    } catch (error) {
      this.error.set(error);
      const code = apiErrorCode(error);
      if (code === 'concurrency.conflict' || code === 'request.invalid_transition')
        this.conflict.emit();
    } finally {
      this.saving.set(null);
    }
  }
}
