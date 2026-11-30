import { httpResource } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormControl, ReactiveFormsModule } from '@angular/forms';
import { TranslocoDirective, TranslocoService } from '@jsverse/transloco';
import {
  IconAlertTriangle,
  IconLock,
  IconSend,
  IconTrash,
  TablerIconComponent,
} from '@tabler/icons-angular';
import { AuthService } from '../../core/auth/auth.service';
import { serverFieldCodes } from '../../core/forms/coded';
import { ApiErrors } from '../../core/http/api-error';
import { LocalDatePipe } from '../../core/i18n/local-date.pipe';
import { Button } from '../../shared/ui/button/button';
import { Confirm } from '../../shared/ui/dialog/dialog';
import { Field, FieldInput } from '../../shared/ui/field/field';
import { CommentItem, REQUESTS_URL, RequestDetails, RequestsApi } from './requests.api';

const BODY_MAX = 2000; // RequestComment.BodyMaxLength

/**
 * The request's conversation (D30): oldest first, so it reads top to bottom. Internal comments (D12) are marked with
 * a lock and a canary edge; the API never sends them to a Requester. Writing needs the request's "comment" action.
 */
@Component({
  selector: 'app-conversation',
  imports: [
    ReactiveFormsModule,
    TranslocoDirective,
    TablerIconComponent,
    LocalDatePipe,
    Button,
    Field,
    FieldInput,
  ],
  template: `
    <ng-container *transloco="let t">
      <h2 id="conversation-heading">{{ t('requests.comments.title') }}</h2>
      @if (comments.error(); as loadError) {
        <p class="alert" role="alert">
          <tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(apiErrors.key(loadError)) }}
        </p>
      } @else if (comments.hasValue()) {
        @if (comments.value().length === 0) {
          <p class="muted">{{ t('requests.comments.empty') }}</p>
        } @else {
          <ol class="comments">
            @for (c of comments.value(); track c.id) {
              <li [class.internal]="c.isInternal">
                <div class="head">
                  <bdi class="author">{{
                    c.author.displayName ?? t('requests.removedPerson')
                  }}</bdi>
                  @if (c.isInternal) {
                    <span class="flag">
                      <tabler-icon [icon]="icons.internal" aria-hidden="true" />{{
                        t('requests.comments.internal')
                      }}
                    </span>
                  }
                  <span class="date">{{ c.createdAt | localDate }}</span>
                  @if (c.canDelete) {
                    <button
                      appButton
                      variant="ghost"
                      type="button"
                      class="delete"
                      [attr.aria-label]="t('requests.comments.delete')"
                      [loading]="deleting() === c.id"
                      (click)="remove(c)"
                    >
                      <tabler-icon [icon]="icons.delete" aria-hidden="true" />
                    </button>
                  }
                </div>
                @if (c.deleted) {
                  <p class="body muted">{{ t('requests.comments.deleted') }}</p>
                } @else {
                  <p class="body" dir="auto">{{ c.body }}</p>
                }
              </li>
            }
          </ol>
        }
      } @else {
        <p class="muted" aria-busy="true">{{ t('common.loading') }}</p>
      }

      <div role="alert">
        @if (alertKey(); as key) {
          <p class="alert"><tabler-icon [icon]="icons.alert" aria-hidden="true" />{{ t(key) }}</p>
        }
      </div>
      @if (canWrite()) {
        <form class="compose" (submit)="send($event)" novalidate>
          <app-field [label]="t('requests.comments.label')" [error]="bodyError(t)">
            <textarea
              appInput
              rows="3"
              dir="auto"
              [maxLength]="bodyMax"
              [formControl]="body"
            ></textarea>
          </app-field>
          @if (mayMarkInternal()) {
            <label class="check">
              <input type="checkbox" [formControl]="internal" />
              <span>
                {{ t('requests.comments.markInternal') }}
                <span class="check-hint">{{ t('requests.comments.internalHint') }}</span>
              </span>
            </label>
          }
          <div>
            <button appButton variant="primary" type="submit" [loading]="sending()">
              <tabler-icon [icon]="icons.send" aria-hidden="true" />{{
                t('requests.comments.send')
              }}
            </button>
          </div>
        </form>
      } @else {
        <p class="muted">{{ t('requests.comments.readOnly') }}</p>
      }
    </ng-container>
  `,
  styles: `
    :host,
    .compose {
      display: grid;
      gap: var(--space-3);
    }

    h2 {
      font-size: var(--fs-xl);
    }

    .muted {
      margin: 0;
      color: var(--color-text-muted);
    }

    .comments {
      display: grid;
      gap: var(--space-3);
      margin: 0;
      padding: 0;
      list-style: none;

      li {
        display: grid;
        gap: var(--space-1);
        padding: var(--space-2) var(--space-3);
        border-inline-start: var(--space-1) solid var(--color-border);
      }

      // Internal: a canary edge on paper, plus the lock and the word, so colour is never the only signal.
      .internal {
        border-inline-start-color: var(--color-highlight);
        background: var(--color-page);
      }
    }

    .head {
      display: flex;
      flex-wrap: wrap;
      align-items: center;
      gap: var(--space-1) var(--space-3);
    }

    .author {
      font-weight: var(--fw-semibold);
    }

    .flag {
      display: inline-flex;
      align-items: center;
      gap: var(--space-1);
      font-size: var(--fs-sm);
      font-weight: var(--fw-semibold);
    }

    .date {
      color: var(--color-text-muted);
      font-family: var(--font-numeric);
      font-size: var(--fs-sm);
      font-variant-numeric: tabular-nums;
    }

    .delete {
      margin-inline-start: auto;
    }

    .body {
      margin: 0;
      max-inline-size: 68ch;
      white-space: pre-line;
      overflow-wrap: anywhere;
    }

    .check {
      display: flex;
      align-items: flex-start;
      gap: var(--space-3);
      cursor: pointer;

      input {
        inline-size: var(--space-5);
        block-size: var(--space-5);
        margin: 0;
        accent-color: var(--color-accent);
      }
    }

    .check-hint {
      display: block;
      color: var(--color-text-muted);
      font-size: var(--fs-sm);
    }
  `,
  host: { class: 'panel', role: 'region', 'aria-labelledby': 'conversation-heading' },
})
export class Conversation {
  private readonly api = inject(RequestsApi);
  private readonly auth = inject(AuthService);
  private readonly confirm = inject(Confirm);
  private readonly transloco = inject(TranslocoService);
  protected readonly apiErrors = inject(ApiErrors);

  readonly request = input.required<RequestDetails>();

  // Keyed by the id alone (a computed string only notifies when it changes): a status move hands the page a new
  // request object, which must not refetch the conversation.
  private readonly requestId = computed(() => this.request().id);
  protected readonly comments = httpResource<CommentItem[]>(
    () => `${REQUESTS_URL}/${this.requestId()}/comments`,
  );
  protected readonly canWrite = computed(() => this.request().actions.includes('comment'));
  protected readonly mayMarkInternal = computed(() => this.auth.user()?.role !== 'Requester');
  protected readonly body = new FormControl('', { nonNullable: true });
  protected readonly internal = new FormControl(false, { nonNullable: true });
  protected readonly sending = signal(false);
  protected readonly deleting = signal<string | null>(null);
  private readonly error = signal<unknown>(null);
  private readonly submitted = signal(false);
  protected readonly bodyMax = BODY_MAX;
  protected readonly icons = {
    alert: IconAlertTriangle,
    internal: IconLock,
    send: IconSend,
    delete: IconTrash,
  };

  constructor() {
    this.body.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.error.set(null));
  }

  protected bodyError(t: (key: string) => string): string | null {
    const code =
      serverFieldCodes(this.error())['body'] ??
      (this.submitted() && !this.body.value.trim() ? 'comment.body_invalid' : null);
    return code ? t(this.apiErrors.codeKey(code)) : null;
  }

  protected alertKey(): string | null {
    const error = this.error();
    return error && !serverFieldCodes(error)['body'] ? this.apiErrors.key(error) : null;
  }

  protected async send(event: Event): Promise<void> {
    event.preventDefault();
    this.submitted.set(true);
    this.error.set(null);
    const body = this.body.value.trim();
    if (!body || this.sending()) return;

    this.sending.set(true);
    try {
      const created = await this.api.comment(this.request().id, body, this.internal.value);
      this.comments.update((list) => [...(list ?? []), created]);
      this.body.reset('');
      this.internal.reset(false);
      this.submitted.set(false);
    } catch (error) {
      this.error.set(error);
    } finally {
      this.sending.set(false);
    }
  }

  protected async remove(comment: CommentItem): Promise<void> {
    const ok = await this.confirm.ask({
      title: this.transloco.translate('requests.comments.deleteConfirm.title'),
      message: this.transloco.translate('requests.comments.deleteConfirm.message'),
      confirm: this.transloco.translate('requests.comments.delete'),
      danger: true,
    });
    if (!ok) return;

    this.deleting.set(comment.id);
    this.error.set(null);
    try {
      await this.api.deleteComment(this.request().id, comment.id);
      this.comments.update((list) =>
        list?.map((c) =>
          c.id === comment.id ? { ...c, body: null, deleted: true, canDelete: false } : c,
        ),
      );
    } catch (error) {
      this.error.set(error);
    } finally {
      this.deleting.set(null);
    }
  }
}
