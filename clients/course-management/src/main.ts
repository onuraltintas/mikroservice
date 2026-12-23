import { bootstrapApplication } from '@angular/platform-browser';
import { AppComponent } from './app/app.component';
import { provideHttpClient, withXhr } from '@angular/common/http';

bootstrapApplication(AppComponent, { providers: [provideHttpClient(withXhr())] }).catch(error => console.error(error));
