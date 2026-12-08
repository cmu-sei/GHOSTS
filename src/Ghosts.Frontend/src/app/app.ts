import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { HelpService } from './core/services/help.service';
import { GuideComponent } from './shared/components/guide/guide.component';
import { NavigationComponent } from './shared/components/navigation/navigation.component';
import { ChangeDetectionStrategy } from '@angular/core';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet, NavigationComponent, GuideComponent],
  templateUrl: './app.html',
  styleUrl: './app.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { '(document:keydown)': 'help.key($event)' }
})
export class App {
  protected readonly help = inject(HelpService);
}
