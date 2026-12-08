import { Component } from '@angular/core';
import { RouterOutlet } from '@angular/router';

/** Root is only a router host; the authenticated chrome lives in ShellComponent. */
@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: '<router-outlet />',
})
export class App {}
