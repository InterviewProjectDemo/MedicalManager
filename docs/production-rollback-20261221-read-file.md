# Production rollback — Read file, 21 December 2026

Taken before the deploy that keeps Read file responsive while a dialysis photo is read, and that takes pulse from the HR column. The image below was the running task on ECS before `:latest` moved. Restoring it brings back the earlier reader, which could leave Read file looking idle while the production server stayed busy.

| | |
| --- | --- |
| Date | 2026-12-21 |
| Account / region | 041755786175 / us-east-1 |
| Cluster | medicalmanager |
| Service | medicalmanager-app |
| Task definition at backup | `medicalmanager-app:12` |
| Running task at backup | `arn:aws:ecs:us-east-1:041755786175:task/medicalmanager/59b06496313a42a59af1e9be732300d3` |
| ECR repository | medicalmanager |
| Backup tag | `backup-20261221-pre-read-file` |
| Image digest | `sha256:01785fd69dbeb474ad071227ffc74d367e075662e3c07092339923dee71785af` |
| linux/amd64 manifest | `sha256:493d928cede1b363c03fed2a653bba6f871075bab726986685df736911f1cc3f` |
| Git branch | `registration-update-video-instruction-added` |

The task definition names `medicalmanager:latest`. After this deploy, `:latest` is a different image, so pointing the service at task definition revision 12 does not restore this build. Restore the backup tag instead. That registers a new task definition whose container image is the backup tag, then starts a new deployment. Other stack parameters stay at their previous values. Do not deregister task definitions or delete the backup image.

From the repo root, with the AWS CLI:

```powershell
$aws = "aws"
$image = "041755786175.dkr.ecr.us-east-1.amazonaws.com/medicalmanager:backup-20261221-pre-read-file"

& $aws cloudformation deploy `
  --region us-east-1 `
  --stack-name medicalmanager `
  --template-file aws\cloudformation.yml `
  --capabilities CAPABILITY_NAMED_IAM `
  --parameter-overrides "ImageUri=$image"

& $aws ecs update-service `
  --region us-east-1 `
  --cluster medicalmanager `
  --service medicalmanager-app `
  --force-new-deployment
```

Wait until the service rollout is `COMPLETED` and the running task reports `HEALTHY`.
