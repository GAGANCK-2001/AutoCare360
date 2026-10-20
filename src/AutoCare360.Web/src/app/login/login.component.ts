import { Component } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';

@Component({
  selector: 'app-login',
  standalone: true,
  imports: [FormsModule],
  templateUrl: './login.component.html',
  styleUrl: './login.component.css',
})
export class LoginComponent {
  username = '';
  password = '';
  tenantId = '';
  showPassword = false;

  constructor(private readonly router: Router) {}

  submit(): void {
    // Preview navigation only. Credentials are not verified or saved.
    sessionStorage.setItem('autocare360.previewUser', this.username.trim());
    sessionStorage.setItem('autocare360.previewTenant', this.tenantId.trim());
    void this.router.navigateByUrl('/dashboard');
  }
}
