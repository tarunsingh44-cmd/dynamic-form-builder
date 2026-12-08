import { Injectable, inject } from '@angular/core';
import { MatSnackBar, MatSnackBarConfig } from '@angular/material/snack-bar';

/**
 * One notification surface for the whole app. Features never construct snackbars
 * themselves, so tone and duration stay consistent.
 */
@Injectable({ providedIn: 'root' })
export class NotificationService {
  private readonly snackBar = inject(MatSnackBar);

  private readonly base: MatSnackBarConfig = {
    horizontalPosition: 'center',
    verticalPosition: 'bottom',
  };

  success(message: string): void {
    this.snackBar.open(message, 'Dismiss', {
      ...this.base,
      duration: 3000,
      panelClass: 'fe-snack-success',
    });
  }

  info(message: string): void {
    this.snackBar.open(message, 'Dismiss', {
      ...this.base,
      duration: 4000,
    });
  }

  /** Errors stay longer and require dismissal context — they are not auto-hidden fast. */
  error(message: string): void {
    this.snackBar.open(message, 'Dismiss', {
      ...this.base,
      duration: 7000,
      panelClass: 'fe-snack-error',
    });
  }
}
